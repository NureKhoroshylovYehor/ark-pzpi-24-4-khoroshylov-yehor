"""Тимчасовий скетч з тих самих файлів, що й у PlatformIO."""
from pathlib import Path
import shutil
import subprocess
import tempfile

root = Path(__file__).resolve().parents[1]
with tempfile.TemporaryDirectory() as temp:
    sketch = Path(temp) / "Thermal84"
    sketch.mkdir()
    (sketch / "Thermal84.ino").write_text("// setup() і loop() у main.cpp\n", encoding="utf-8")
    for group in ("include", "src"):
        for f in (root / group).iterdir():
            if f.suffix in (".hpp", ".cpp"):
                shutil.copy2(f, sketch / f.name)
    subprocess.run(["arduino-cli", "compile", "-j", "6", "--fqbn",
                    "esp32:esp32:esp32:PartitionScheme=huge_app",
                    "--build-property", "compiler.cpp.extra_flags=-std=gnu++17",
                    str(sketch)], check=True)
