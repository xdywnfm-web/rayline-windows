"""Ищет в файлах то, чему не место в репозитории: ключи, токены, коды, почту, пути с именем
пользователя и чужие адреса. Заглядывает и внутрь программ.

    python tools/leaks.py ФАЙЛ_ИЛИ_ПАПКА...

Код возврата 1, если что-то нашлось.
"""
import collections
import ipaddress
import os
import re
import sys

PATTERNS = {
    "папка пользователя": rb"(?:/Users/|/home/|[A-Za-z]:[\\/]Users[\\/])[A-Za-z0-9._-]{2,40}",
    "закрытый ключ": rb"-----BEGIN [A-Z ]*PRIVATE KEY-----\s*[A-Za-z0-9+/]{20}",
    "токен": rb"gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,}|sk-[A-Za-z0-9-]{24,}|AKIA[0-9A-Z]{16}",
    "профиль": rb"kvant://share/[A-Za-z0-9_-]{30,}",
    "почта": rb"[A-Za-z0-9._%+-]{2,40}@[A-Za-z0-9-]+\.(?:com|ru|org|net|io|dev|me|bd)\b",
    "адрес": rb"(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}(?![\d.])",
}
# Общеизвестные DNS и примеры, сети и номера версий.
KNOWN = {
    "1.1.1.1", "8.8.8.8", "9.9.9.9", "149.112.112.112", "93.184.215.14", "151.101.1.1", "128.0.0.0", "224.0.0.0",
    "224.0.0.251", "255.255.255.255", "172.32.0.1", "11.0.0.1", "26.0.0.1", "6.0.0.0", "1.0.0.0", "159.0.0.0",
}
# Авторы библиотек в текстах лицензий и в OpenSSL.
LICENSES = {"THIRD_PARTY.txt", "LICENSE-Kvant.txt"}
KNOWN_MAIL = {"appro@openssl.org"}


def files(roots):
    for root in roots:
        if os.path.isfile(root):
            yield root
        for folder, folders, names in os.walk(root):
            folders[:] = [name for name in folders if name not in (".git", "out", "dist")]
            yield from (os.path.join(folder, name) for name in names)


def search(path):
    data = open(path, "rb").read()
    program = path.endswith((".exe", ".dll"))
    found = collections.defaultdict(set)
    for view in (data, data[::2], data[1::2]) if program else (data,):
        for kind, pattern in PATTERNS.items():
            for hit in re.findall(pattern, view):
                text = hit.decode("latin1")
                if kind == "адрес":
                    try:
                        if not ipaddress.ip_address(text).is_global or text in KNOWN:
                            continue
                    except ValueError:
                        continue
                if kind == "почта" and (os.path.basename(path) in LICENSES or text in KNOWN_MAIL):
                    continue
                found[kind].add(text[:60])
    return found


def main():
    bad = 0
    for path in files(sys.argv[1:] or ["."]):
        for kind, hits in search(path).items():
            bad += 1
            print(f"{path}: {kind}: {', '.join(sorted(hits)[:5])}")
    print("утечек не найдено" if not bad else f"найдено: {bad}")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
