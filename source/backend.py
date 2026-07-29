from __future__ import annotations

import argparse
import logging
import os
import sys
import tempfile
import traceback
from datetime import datetime
from pathlib import Path

from iv_core import generate_report


def configure_output() -> None:
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace", line_buffering=True)
        sys.stderr.reconfigure(encoding="utf-8", errors="replace", line_buffering=True)
    except Exception:
        pass


def configure_logging() -> None:
    base = Path(os.environ.get("LOCALAPPDATA", tempfile.gettempdir())) / "IVReportTool"
    try:
        base.mkdir(parents=True, exist_ok=True)
    except OSError:
        base = Path(tempfile.gettempdir()) / "IVReportTool"
        base.mkdir(parents=True, exist_ok=True)
    logging.basicConfig(
        filename=base / "app.log",
        level=logging.INFO,
        format="%(asctime)s %(levelname)s %(message)s",
        encoding="utf-8",
    )


def main(argv: list[str] | None = None) -> int:
    configure_output()
    configure_logging()
    parser = argparse.ArgumentParser(description="NI 4139 IV report backend")
    parser.add_argument("--output-dir", required=True)
    parser.add_argument("--name", default=f"IV曲线对比报告_{datetime.now():%Y%m%d_%H%M}")
    parser.add_argument("paths", nargs="+")
    args = parser.parse_args(argv)
    try:
        pptx, csv_file = generate_report(args.paths, args.output_dir, args.name, progress=lambda message: print(f"PROGRESS={message}"))
        print(f"RESULT_PPTX={pptx}")
        print(f"RESULT_CSV={csv_file}")
        return 0
    except Exception as exc:
        logging.error("Backend generation failed\n%s", traceback.format_exc())
        print(f"ERROR={exc}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())

