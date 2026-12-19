# SPDX-License-Identifier: MIT
# Copyright (c) 2026 Moholo Inc.
"""Check RGB captures from the standalone Unity transparency test."""
from pathlib import Path
import sys

import numpy as np
from PIL import Image

root = Path(sys.argv[1])
log = Path(sys.argv[2]).read_text(encoding="utf-8", errors="replace")


def read(name):
    with Image.open(root / (name + ".png")) as image:
        pixels = np.asarray(image.convert("RGB"), dtype=np.int16)
    assert pixels.shape == (512, 800, 3), name
    return pixels


def diff(a, b):
    return np.max(np.abs(a - b), axis=2)


def compare(name, actual, expected):
    error = diff(actual, expected)
    print(name, "maximum channel error", error.max(), "different pixels", np.count_nonzero(error))
    assert not error.any(), name


assert "BLEND DONE errors=0" in log
assert "BLEND override view=False offscreen=False" in log
assert ("BLEND normal view=False offscreen=True" in log) == ("pipeline=BuiltIn" in log)
assert "BLEND view-split view=True" in log and "BLEND vertex-split view=False" in log

# The pane crosses the center of the Gaussian at x=400. The two particles
# sit on the same respective sides of that depth on the left and right.
for case in ("vertex", "view", "ui", "particles", "ortho"):
    early, late, split = [read(case + "-" + tag) for tag in ("early", "late", "split")]
    distinct = diff(early, late) > 4
    assert distinct[:, :400].sum() > 10000 and distinct[:, 400:].sum() > 10000, case
    compare(case, split, np.concatenate((late[:, :400], early[:, 400:]), axis=1))

for first, second in (("two-mid", "two-split"), ("vertex-split", "vertex-repeat"),
                      ("view-split", "view-repeat"), ("vertex-split", "cpu-split"),
                      ("cpu-split", "override"), ("normal", "offscreen")):
    compare(second, read(second), read(first))

# The opaque rectangle must still cover the layer at the center.
assert np.max(np.abs(read("wall")[200:310, 375:425] - [191, 163, 33])) <= 1
for order in ("early", "late"):
    assert np.count_nonzero(diff(read("knot-split"), read("knot-" + order)) > 4) > 3000
print("All transparency checks passed.")
