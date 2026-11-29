"""Reads a uiautomator dump on stdin and prints the middle of the first element with the given text."""
import re
import sys
import xml.etree.ElementTree as ET

for node in ET.fromstring(sys.stdin.buffer.read()).iter("node"):
    if node.get("text") == sys.argv[1]:
        x0, y0, x1, y1 = map(int, re.findall(r"\d+", node.get("bounds")))
        print((x0 + x1) // 2, (y0 + y1) // 2)
        break
else:
    sys.exit(1)
