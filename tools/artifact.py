#!/usr/bin/env python3
"""Turns app/index.html (the page the Windows program shows) into the online version:
fonts from Google Fonts and Three.js from cdnjs instead of the files next to the page.

    python tools/artifact.py OUT.html
"""
import os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
FONTS = ('<link rel="preconnect" href="https://fonts.googleapis.com">\n'
         '<link href="https://fonts.googleapis.com/css2?family=IBM+Plex+Sans+Arabic:wght@400;600;700&display=swap" rel="stylesheet">\n')
THREE = '<script src="https://cdnjs.cloudflare.com/ajax/libs/three.js/r128/three.min.js"></script>'


def convert(s):
    s = re.sub(r"(?is)^\s*<!doctype html>\s*<html[^>]*>\s*<head>\s*", "", s)
    s = re.sub(r'(?i)<meta charset="[^"]*">\s*', "", s, count=1)
    s = re.sub(r'(?i)<meta name="viewport"[^>]*>\s*', "", s, count=1)
    s, n = re.subn(r"(?s)<style>\s*@font-face.*?</style>\s*", FONTS, s, count=1)
    if n != 1:
        raise SystemExit("font block not found")
    s, n = re.subn(r'<script src="three\.min\.js"></script>', THREE, s, count=1)
    if n != 1:
        raise SystemExit("three.min.js tag not found")
    s = re.sub(r"(?i)\s*</head>\s*<body>\s*", "\n", s, count=1)
    s = re.sub(r"(?is)\s*</body>\s*</html>\s*$", "\n", s)
    return s


if __name__ == "__main__":
    with open(os.path.join(ROOT, "app", "index.html"), encoding="utf-8") as f:
        page = convert(f.read())
    with open(sys.argv[1], "w", encoding="utf-8") as f:
        f.write(page)
    print("wrote", sys.argv[1], len(page), "chars")
