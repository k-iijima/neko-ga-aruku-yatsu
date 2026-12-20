"""3DGS の学習を、借りた GPU（RunPod）で流す。手元の GPU（8GB）では、4K のコマと多い粒がメモリに入らないときに使う。

    python tools/runpod_train.py up                     GPU を借りる（ここから課金が始まる。1時間あたりの値段を表示する）
    python tools/runpod_train.py push <場面の名前>      場面（data/scenes/<名前>）と学習の道具を送る
    python tools/runpod_train.py train <場面の名前> [学習の引数...]   学習する（進み具合を表示する）
    python tools/runpod_train.py pull <場面の名前>      結果（gaussians.ply と記録）を data/out/<名前> に受け取る
    python tools/runpod_train.py down                   GPU を返す（課金が止まる。借りた物の中身は消える）
    python tools/runpod_train.py status                 借りている物と残高

鍵は .env の RUNPOD_TOKEN。接続用の鍵は、リポジトリの外（~/.ssh/runpod_window）に置く。
借りたまま忘れると課金が続くので、終わったら必ず down する。借りている物の id は data/runpod_pod.json（追跡しない）。
"""
import json
import subprocess
import sys
import time
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
REAL3D = Path("D:/projects/real3d")
KEY = Path.home() / ".ssh" / "runpod_window"
STATE = ROOT / "data" / "runpod_pod.json"
GPU = "NVIDIA GeForce RTX 4090"
IMAGE = "runpod/pytorch:2.4.0-py3.11-cuda12.4.1-devel-ubuntu22.04"
NAME = "splat-train"


def token() -> str:
    for line in (ROOT / ".env").read_text(encoding="utf-8").splitlines():
        if line.startswith("RUNPOD_TOKEN="):
            return line.split("=", 1)[1].strip().strip('"')
    raise SystemExit(".env に RUNPOD_TOKEN がない")


def api(query: str) -> dict:
    req = urllib.request.Request("https://api.runpod.io/graphql", json.dumps({"query": query}).encode(),
                                 {"Authorization": f"Bearer {token()}", "Content-Type": "application/json",
                                  "User-Agent": "splat-train/0.1"})
    with urllib.request.urlopen(req, timeout=60) as r:
        out = json.loads(r.read())
    if out.get("errors"):
        raise SystemExit(f"RunPod: {out['errors']}")
    return out["data"]


def pod() -> dict:
    if not STATE.exists():
        raise SystemExit("借りている GPU がない（up で借りる）")
    return json.loads(STATE.read_text(encoding="utf-8"))


def address(pod_id: str) -> tuple:
    data = api(f'query {{ pod(input: {{podId: "{pod_id}"}}) {{ runtime {{ ports {{ ip isIpPublic privatePort publicPort }} }} }} }}')
    for p in ((data["pod"] or {}).get("runtime") or {}).get("ports") or []:
        if p["privatePort"] == 22 and p["isIpPublic"]:
            return p["ip"], p["publicPort"]
    return None


def ssh_args() -> list:
    p = pod()
    return ["-i", str(KEY), "-o", "StrictHostKeyChecking=no", "-o", "UserKnownHostsFile=/dev/null", "-o", "LogLevel=ERROR",
            "-o", "ServerAliveInterval=30"], p["ip"], str(p["port"])


def remote(command: str) -> int:
    opts, ip, port = ssh_args()
    return subprocess.run(["ssh", *opts, "-p", port, f"root@{ip}", command]).returncode


def send(folder: Path, names: list, target: str, skip: tuple = ()) -> None:
    """folder の中の names を、tar で固めて送る（scp は D:\\ で始まるパスを、別の機械の名前と読んでしまう）。"""
    opts, ip, port = ssh_args()
    pack = subprocess.Popen(["tar", "-C", str(folder), *[f"--exclude={x}" for x in skip], "-cf", "-", *names],
                            stdout=subprocess.PIPE)
    code = subprocess.run(["ssh", *opts, "-p", port, f"root@{ip}", f"mkdir -p {target} && tar -C {target} -xf -"], stdin=pack.stdout).returncode
    pack.wait()
    if code or pack.returncode:
        raise SystemExit(f"送れなかった: {names}")


def fetch(remote_folder: str, names: list, target: Path) -> None:
    opts, ip, port = ssh_args()
    target.mkdir(parents=True, exist_ok=True)
    pull_ = subprocess.Popen(["ssh", *opts, "-p", port, f"root@{ip}", f"tar -C {remote_folder} -cf - {' '.join(names)}"], stdout=subprocess.PIPE)
    code = subprocess.run(["tar", "-C", str(target), "-xf", "-"], stdin=pull_.stdout).returncode
    pull_.wait()
    if code or pull_.returncode:
        raise SystemExit(f"受け取れなかった: {names}")


def up() -> None:
    if STATE.exists():
        raise SystemExit(f"すでに借りている: {pod()['id']}（down で返す）")
    public = KEY.with_suffix(".pub").read_text(encoding="utf-8").strip()
    data = api('mutation { podFindAndDeployOnDemand(input: { cloudType: ALL, gpuCount: 1, volumeInGb: 0, containerDiskInGb: 60, '
               f'gpuTypeId: "{GPU}", name: "{NAME}", imageName: "{IMAGE}", ports: "22/tcp", '
               f'env: [{{ key: "PUBLIC_KEY", value: "{public}" }}] }}) {{ id costPerHr }} }}')
    made = data["podFindAndDeployOnDemand"]
    STATE.write_text(json.dumps({"id": made["id"]}), encoding="utf-8")
    print(f"借りた: {made['id']}  {GPU}  1時間 {made['costPerHr']} ドル。つながるのを待つ")
    for _ in range(90):
        time.sleep(10)
        found = address(made["id"])
        if found:
            STATE.write_text(json.dumps({"id": made["id"], "ip": found[0], "port": found[1]}), encoding="utf-8")
            if remote("nvidia-smi --query-gpu=name,memory.total --format=csv,noheader") == 0:
                print("つながった")
                return
    raise SystemExit("つながらない。status で確かめ、だめなら down する")


def push(scene: str) -> None:
    send(ROOT / "data" / "scenes", [scene], "/work/data/scenes", skip=("colmap.db*", "sparse"))
    send(ROOT / "tools", ["train_splat.py"], "/work/tools")
    send(REAL3D, ["real3d"], "/work/real3d_root", skip=("__pycache__",))
    remote("pip install -q gsplat==1.5.3 opencv-python-headless scipy tqdm plyfile 2>&1 | tail -2")


def train(scene: str, extra: list) -> None:
    args = " ".join(extra)
    code = remote(f"cd /work && REAL3D_ROOT=/work/real3d_root python tools/train_splat.py --scene data/scenes/{scene} "
                  f"--out data/out/{scene} {args} > data/out_{scene}.log 2>&1; tail -5 data/out_{scene}.log")
    print("学習:", "終わった" if code == 0 else f"失敗（{code}）")


def pull(scene: str) -> None:
    out = ROOT / "data" / "out" / scene
    fetch(f"/work/data/out/{scene}", ["."], out)
    print("受け取った:", out)


def down() -> None:
    p = pod()
    api(f'mutation {{ podTerminate(input: {{podId: "{p["id"]}"}}) }}')
    STATE.unlink()
    print("返した:", p["id"])


def status() -> None:
    me = api("query { myself { clientBalance currentSpendPerHr pods { id name desiredStatus costPerHr } } }")["myself"]
    print(f"残高 {me['clientBalance']:.2f} ドル、今の課金 1時間 {me['currentSpendPerHr']} ドル")
    for p in me["pods"]:
        print(" ", p["id"], p["name"], p["desiredStatus"], p["costPerHr"])


if __name__ == "__main__":
    command, rest = sys.argv[1], sys.argv[2:]
    {"up": up, "down": down, "status": status}.get(command, lambda: None)()
    if command == "push":
        push(rest[0])
    elif command == "train":
        train(rest[0], rest[1:])
    elif command == "pull":
        pull(rest[0])
