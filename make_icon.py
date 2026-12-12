"""兼容原有的图标生成命令。矢量源文件和导出脚本见 icons 目录。"""
from pathlib import Path
import subprocess


if __name__ == "__main__":
    subprocess.run(["node", Path(__file__).parent / "icons" / "export.cjs"], check=True)
