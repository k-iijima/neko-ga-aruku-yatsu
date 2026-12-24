"""公開リポジトリに出すための写しを data/public_repo に作る。手元の履歴は変えない。どこにも送らない。

    python tools/public_copy.py "名前" 公開用のメールアドレス

- 生成した音（ElevenLabs）を、過去の履歴からも外す。規約で、音声ファイルを単体で配れない（ゲームに組み込んで配るのはよい）。
- 作者欄を、渡した名前とアドレスに替える。
- 鍵らしい文字列と .env の値が、どのコミットにも残っていないことを確かめる。見つけたら、場所だけを出して失敗にする。
同じ履歴からは毎回同じ写しができるので、次に送るときは続きだけになる。
"""
import os
import re
import shutil
import stat
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "data" / "public_repo"
DROP = ["Assets/Art/Audio", "Assets/Generated/sfx", "Assets/Generated/music"]
KEYS = re.compile(rb"AIza[\w-]{30}|\bsk_[0-9a-f]{40}|\bsk-[\w-]{20}|\brpa_\w{20}|\bgh[pousr]_\w{30}|-----BEGIN [A-Z ]*PRIVATE KEY|\bxox[bap]-|\bya29\.|\bAKIA[0-9A-Z]{16}|192\.168\.\d+\.\d+")


def git(*args: str, cwd: Path = OUT, **more) -> bytes:
    return subprocess.run(["git", *args], cwd=cwd, check=True, stdout=subprocess.PIPE, **more).stdout


def secrets() -> list:
    """.env の値のうち、鍵になりうる長さの物。"""
    env = ROOT / ".env"
    if not env.exists():
        return []
    values = [line.split("=", 1)[1].strip().strip("\"'") for line in env.read_text(encoding="utf-8").splitlines() if "=" in line and not line.lstrip().startswith("#")]
    return [v.encode() for v in values if len(v) >= 16]


def check(old_mail: bytes) -> list:
    found = []
    known = secrets()
    for entry in git("rev-list", "--objects", "--all").splitlines():
        sha, _, name = entry.partition(b" ")
        kind = git("cat-file", "-t", sha.decode()).strip()
        if kind == b"tree":
            continue
        body = git("cat-file", kind.decode(), sha.decode())
        if KEYS.search(body) or any(v in body for v in known) or old_mail in body:
            found.append(f"{sha.decode()[:10]} {name.decode(errors='replace') or 'コミット'}")
        if name.lower().endswith((b".ogg", b".mp3", b".wav")):
            found.append(f"音が残っている: {name.decode()}")
    return found


def main(name: str, mail: str) -> int:
    def writable(func, path, _):
        os.chmod(path, stat.S_IWRITE)
        func(path)

    if OUT.exists():
        shutil.rmtree(OUT, onerror=writable)
    git("clone", "--no-hardlinks", "--quiet", str(ROOT), str(OUT), cwd=ROOT)
    git("remote", "remove", "origin")
    env = {**os.environ, "FILTER_BRANCH_SQUELCH_WARNING": "1", "PUBLIC_NAME": name, "PUBLIC_MAIL": mail}
    who = "".join(f'export GIT_{r}_NAME="$PUBLIC_NAME" GIT_{r}_EMAIL="$PUBLIC_MAIL"; ' for r in ("AUTHOR", "COMMITTER"))
    drop = "git rm -r --cached --ignore-unmatch --quiet -- " + " ".join(f"{d} {d}.meta" for d in DROP)
    git("filter-branch", "--force", "--env-filter", who, "--index-filter", drop, "--", "--all", env=env)
    # 書き換える前のコミットを消す
    for ref in git("for-each-ref", "--format=%(refname)", "refs/original").decode().split():
        git("update-ref", "-d", ref)
    git("reflog", "expire", "--expire=now", "--all")
    git("gc", "--prune=now", "--quiet")
    git("reset", "--hard", "--quiet")
    found = check(git("log", "-1", "--format=%ae", cwd=ROOT).strip())
    print("コミット", git("rev-list", "--count", "HEAD").decode().strip(), "/ 作者", set(git("log", "--format=%an <%ae>").decode().splitlines()))
    print("残っていた物:", "\n  ".join(found) if found else "なし")
    return 1 if found else 0


if __name__ == "__main__":
    if len(sys.argv) != 3:
        print(__doc__)
        sys.exit(2)
    sys.exit(main(*sys.argv[1:]))
