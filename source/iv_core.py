from __future__ import annotations

import csv
import json
import logging
import os
import re
import shutil
import subprocess
import sys
import tempfile
from dataclasses import dataclass
from datetime import datetime
from pathlib import Path
from typing import Callable, Iterable


HERE = Path(__file__).resolve().parent
DEV_VENDOR = HERE.parent / "build_vendor"
if DEV_VENDOR.exists():
    sys.path.insert(0, str(DEV_VENDOR))

import numpy as np
from nptdms import TdmsFile


INVALID_FILENAME = re.compile(r'[<>:"/\\|?*\x00-\x1f]')
TIMESTAMP_IN_NAME = re.compile(r"(\d{4}-\d{2}-\d{2})[ _](\d{2})-(\d{2})-(\d{2})")


def app_resource(name: str) -> Path:
    return Path(getattr(sys, "_MEIPASS", HERE)) / name


@dataclass
class CurveData:
    label: str
    source_file: str
    channel: str
    voltage_v: list[float]
    measured_voltage_v: list[float]
    current_a: list[float]
    compliance_event_count: int


def report_progress(callback: Callable[[str], None] | None, message: str) -> None:
    logging.info(message)
    if callback:
        callback(message)


def sanitize_filename(value: str) -> str:
    cleaned = INVALID_FILENAME.sub("_", value).strip().rstrip(".")
    return cleaned or f"IV_Comparison_{datetime.now():%Y%m%d_%H%M%S}"


def collect_tdms_files(paths: Iterable[str | Path]) -> list[Path]:
    found: dict[str, Path] = {}
    for raw in paths:
        path = Path(raw).expanduser()
        if path.is_dir():
            candidates = path.rglob("*.tdms")
        elif path.is_file() and path.suffix.lower() == ".tdms":
            candidates = [path]
        else:
            continue
        for item in candidates:
            resolved = item.resolve()
            found[str(resolved).casefold()] = resolved
    return sorted(found.values(), key=lambda p: (p.parent.name.casefold(), p.name.casefold()))


def find_sweep_group(tdms: TdmsFile):
    for group in tdms.groups():
        if "sweep" in group.name.casefold():
            return group
    raise ValueError("未找到 Sweep 数据组")


def find_measurement_channel(group, description: str):
    description_fold = description.casefold()
    for channel in group.channels():
        prop = str(channel.properties.get("NI_ChannelDescription", "")).casefold()
        if prop == description_fold or description_fold in channel.name.casefold():
            return channel
    raise ValueError(f"未找到 {description} 通道")


def normalize_voltage(measured: np.ndarray) -> tuple[np.ndarray, float]:
    if measured.size == 0:
        raise ValueError("电压通道没有数据")
    if measured.size == 1:
        return np.round(measured, 6), 0.0
    diffs = np.diff(measured)
    if not np.all(diffs > 0):
        raise ValueError("电压点不是严格递增，暂不支持自动比较")
    measured_step = float(np.median(diffs))
    if abs(measured_step - 0.2) <= 0.005:
        step = 0.2
        start = round(float(measured[0]) / step) * step
        nominal = start + np.arange(measured.size, dtype=float) * step
        if float(np.max(np.abs(measured - nominal))) <= 0.005:
            return np.round(nominal, 6), step
    return np.round(measured, 6), round(measured_step, 6)


def parse_tdms(path: Path) -> CurveData:
    tdms = TdmsFile.read(path)
    sweep = find_sweep_group(tdms)
    voltage_channel = find_measurement_channel(sweep, "Voltage")
    current_channel = find_measurement_channel(sweep, "Current")
    measured_voltage = np.asarray(voltage_channel[:], dtype=float)
    current_a = np.asarray(current_channel[:], dtype=float)
    if measured_voltage.size != current_a.size:
        raise ValueError("电压和电流通道的点数不一致")
    if not np.all(np.isfinite(measured_voltage)) or not np.all(np.isfinite(current_a)):
        raise ValueError("数据中包含 NaN 或无穷值")
    nominal_voltage, _ = normalize_voltage(measured_voltage)

    compliance_count = 0
    for group in tdms.groups():
        if "compliance" in group.name.casefold() and group.channels():
            compliance_count = int(np.count_nonzero(np.asarray(group.channels()[0][:], dtype=int)))
            break
    channel_name = re.sub(
        r"\s+Current\s*\(A\)\s*$",
        "",
        current_channel.name,
        flags=re.IGNORECASE,
    )
    return CurveData(
        label=path.parent.name or path.stem,
        source_file=str(path),
        channel=channel_name,
        voltage_v=[float(value) for value in nominal_voltage],
        measured_voltage_v=[float(value) for value in measured_voltage],
        current_a=[float(value) for value in current_a],
        compliance_event_count=compliance_count,
    )


def ensure_unique_labels(curves: list[CurveData]) -> None:
    counts: dict[str, int] = {}
    for curve in curves:
        counts[curve.label.casefold()] = counts.get(curve.label.casefold(), 0) + 1
    used: set[str] = set()
    for curve in curves:
        label = curve.label
        if counts[label.casefold()] > 1:
            stem = Path(curve.source_file).stem
            match = TIMESTAMP_IN_NAME.search(stem)
            label = f"{label} · {match.group(0) if match else stem}"
        original = label
        index = 2
        while label.casefold() in used:
            label = f"{original} ({index})"
            index += 1
        curve.label = label
        used.add(label.casefold())


def validate_common_voltage(curves: list[CurveData]) -> tuple[list[float], float]:
    if not curves:
        raise ValueError("没有可用曲线")
    reference = np.asarray(curves[0].voltage_v, dtype=float)
    for curve in curves[1:]:
        candidate = np.asarray(curve.voltage_v, dtype=float)
        if candidate.size != reference.size or not np.allclose(candidate, reference, atol=0.002, rtol=0):
            raise ValueError("所选 TDMS 文件的电压点不一致。请只选择电压范围和步进相同的一组文件。")
    step = float(np.median(np.diff(reference))) if reference.size > 1 else 0.0
    return [float(value) for value in reference], round(step, 6)


def choose_current_unit(curves: list[CurveData]) -> tuple[str, float]:
    max_abs = max((abs(value) for curve in curves for value in curve.current_a), default=0.0)
    if max_abs >= 1e-3:
        return "mA", 1e3
    if max_abs >= 1e-6:
        return "µA", 1e6
    return "nA", 1e9


def locate_node_runtime() -> Path:
    candidates: list[Path] = []
    if os.environ.get("IV_REPORT_NODE"):
        candidates.append(Path(os.environ["IV_REPORT_NODE"]))
    candidates.append(
        Path.home() / ".cache" / "codex-runtimes" / "codex-primary-runtime" / "dependencies" / "node" / "bin" / "node.exe"
    )
    if shutil.which("node"):
        candidates.append(Path(shutil.which("node")))
    for candidate in candidates:
        if candidate.is_file():
            return candidate
    raise RuntimeError("未找到 Node.js。请保留 Codex Desktop，或设置 IV_REPORT_NODE。")


def locate_artifact_tool() -> Path:
    candidates: list[Path] = []
    if os.environ.get("IV_REPORT_ARTIFACT_TOOL"):
        candidates.append(Path(os.environ["IV_REPORT_ARTIFACT_TOOL"]))
    candidates.append(
        Path.home()
        / ".cache"
        / "codex-runtimes"
        / "codex-primary-runtime"
        / "dependencies"
        / "node"
        / "node_modules"
        / "@oai"
        / "artifact-tool"
    )
    for candidate in candidates:
        if (candidate / "package.json").is_file():
            return candidate
    raise RuntimeError("未找到 PowerPoint 生成组件。请保留 Codex Desktop，或设置 IV_REPORT_ARTIFACT_TOOL。")


def write_comparison_csv(csv_path: Path, voltage: list[float], payload_curves: list[dict], unit: str) -> None:
    with csv_path.open("w", newline="", encoding="utf-8-sig") as handle:
        writer = csv.writer(handle)
        writer.writerow(["Voltage (V)", *[f"{item['label']} Current ({unit})" for item in payload_curves]])
        for index, voltage_value in enumerate(voltage):
            writer.writerow([voltage_value, *[item["current_values"][index] for item in payload_curves]])


def generate_report(
    input_paths: Iterable[str | Path],
    output_dir: str | Path,
    report_name: str,
    progress: Callable[[str], None] | None = None,
) -> tuple[Path, Path]:
    files = collect_tdms_files(input_paths)
    if not files:
        raise ValueError("未找到 .tdms 文件")
    report_progress(progress, f"找到 {len(files)} 个 TDMS 文件，正在解析…")

    curves: list[CurveData] = []
    errors: list[str] = []
    for index, file_path in enumerate(files, start=1):
        report_progress(progress, f"解析 {index}/{len(files)}：{file_path.name}")
        try:
            curves.append(parse_tdms(file_path))
        except Exception as exc:
            errors.append(f"{file_path}: {exc}")
    if errors:
        raise ValueError("以下文件解析失败：\n" + "\n".join(errors))
    ensure_unique_labels(curves)
    voltage, step = validate_common_voltage(curves)
    unit, factor = choose_current_unit(curves)

    payload_curves = []
    for curve in curves:
        converted = [value * factor for value in curve.current_a]
        payload_curves.append(
            {
                "label": curve.label,
                "source_file": curve.source_file,
                "channel": curve.channel,
                "current_values": converted,
                "summary": {
                    "point_count": len(converted),
                    "current_min": min(converted),
                    "current_max": max(converted),
                    "compliance_event_count": curve.compliance_event_count,
                },
            }
        )
    payload_curves.sort(key=lambda item: item["summary"]["current_max"], reverse=True)

    output = Path(output_dir).expanduser().resolve()
    output.mkdir(parents=True, exist_ok=True)
    safe_name = sanitize_filename(report_name)
    pptx_path = output / f"{safe_name}.pptx"
    csv_path = output / f"{safe_name}_data.csv"
    if pptx_path.exists() or csv_path.exists():
        suffix = datetime.now().strftime("_%H%M%S")
        pptx_path = output / f"{safe_name}{suffix}.pptx"
        csv_path = output / f"{safe_name}{suffix}_data.csv"

    job_dir = Path(tempfile.mkdtemp(prefix="iv_report_tool_"))
    try:
        data_path = job_dir / "report_data.json"
        preview_dir = job_dir / "preview"
        payload = {
            "report_title": report_name.strip() or "NI 4139 IV 曲线对比报告",
            "generated_at": datetime.now().isoformat(timespec="seconds"),
            "voltage_v": voltage,
            "voltage_step_v": step,
            "current_unit": unit,
            "datasets": payload_curves,
        }
        data_path.write_text(json.dumps(payload, ensure_ascii=False, indent=2), encoding="utf-8")
        write_comparison_csv(csv_path, voltage, payload_curves, unit)

        node = locate_node_runtime()
        artifact_tool = locate_artifact_tool()
        generator = app_resource("report_generator.mjs")
        if not generator.is_file():
            raise RuntimeError(f"报告生成器缺失：{generator}")
        report_progress(progress, "正在生成可编辑 PowerPoint…")
        command = [
            str(node), str(generator), "--data", str(data_path), "--output", str(pptx_path),
            "--artifact-tool", str(artifact_tool), "--preview-dir", str(preview_dir),
        ]
        completed = subprocess.run(
            command,
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            timeout=240,
            creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0),
        )
        logging.info("Generator stdout:\n%s", completed.stdout)
        logging.info("Generator stderr:\n%s", completed.stderr)
        if not pptx_path.is_file() or pptx_path.stat().st_size < 1000:
            raise RuntimeError(
                "PowerPoint 生成失败。\n" + (completed.stderr.strip() or completed.stdout.strip() or f"退出码 {completed.returncode}")
            )
        sidecar = Path(f"{pptx_path}.inspect.ndjson")
        if sidecar.exists():
            sidecar.unlink()
        report_progress(progress, "报告生成完成")
        return pptx_path, csv_path
    except Exception:
        if csv_path.exists() and not pptx_path.exists():
            csv_path.unlink()
        raise
    finally:
        shutil.rmtree(job_dir, ignore_errors=True)

