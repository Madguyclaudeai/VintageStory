#!/usr/bin/env python3
"""Generates the salt-water river blocks (riversaltslow, riversalt, riversaltrapids) from the fresh ones.

Run from the mod folder after editing a fresh river block: python3 tools/gen_salt.py
"""
import os
import re

LIQ = os.path.join(os.path.dirname(__file__), "..", "assets", "rivercurrents", "blocktypes", "liquid")
PAIRS = [("riverslow", "riversaltslow"), ("riverwater", "riversalt"), ("riverrapids", "riversaltrapids")]

for src, dst in PAIRS:
    s = open(os.path.join(LIQ, src + ".json")).read()
    s = s.replace(src + "-", dst + "-").replace('code: "%s"' % src, 'code: "%s"' % dst)
    s = s.replace('liquidCode: "water"', 'liquidCode: "saltwater"')
    s = s.replace('"game:waterportion"', '"game:saltwaterportion"')
    s = re.sub(r'game:block/liquid/(water|rapidwater)2', 'game:block/liquid/saltwater2', s)
    s = re.sub(r'game:block/liquid/(water|rapidwater)"', 'game:block/liquid/saltwater"', s)
    s = s.replace("\t\triverCurrent: true,",
                  "\t\triverCurrent: true,\n\t\t// Salt river water (estuaries, river mouths at the sea): never freezes, like vanilla salt water.\n"
                  "\t\triverSalt: true,\n\t\tfreezable: false,\n\t\tmapColorCode: \"ocean\",", 1)
    s = s.replace("spreadDelay: 75", "spreadDelay: 125")
    s = s.replace("\t\ticeBlockCode: \"game:lakeice\",\n", "")
    s = "// Generated from %s.json by tools/gen_salt.py: edit the fresh version and regenerate.\n" % src + s
    open(os.path.join(LIQ, dst + ".json"), "w").write(s)
    print("wrote", dst)
