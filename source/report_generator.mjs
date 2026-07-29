import fs from "node:fs/promises";
import fsSync from "node:fs";
import path from "node:path";
import { pathToFileURL } from "node:url";


function parseArgs(argv) {
  const args = {};
  for (let index = 0; index < argv.length; index += 1) {
    const key = argv[index];
    if (!key.startsWith("--")) throw new Error(`Unexpected argument: ${key}`);
    const value = argv[index + 1];
    if (!value || value.startsWith("--")) throw new Error(`Missing value for ${key}`);
    args[key.slice(2)] = value;
    index += 1;
  }
  return args;
}


function artifactEntrypoint(packageDir) {
  const candidates = [
    path.join(packageDir, "dist", "node", "artifact_tool.mjs"),
    path.join(packageDir, "dist", "artifact_tool.mjs"),
  ];
  const found = candidates.find((candidate) => fsSync.existsSync(candidate));
  if (!found) throw new Error(`Cannot find artifact-tool entrypoint under ${packageDir}`);
  return found;
}


function niceNumber(value, roundResult) {
  if (!Number.isFinite(value) || value <= 0) return 1;
  const exponent = Math.floor(Math.log10(value));
  const fraction = value / 10 ** exponent;
  let niceFraction;
  if (roundResult) {
    if (fraction < 1.5) niceFraction = 1;
    else if (fraction < 3) niceFraction = 2;
    else if (fraction < 7) niceFraction = 5;
    else niceFraction = 10;
  } else if (fraction <= 1) niceFraction = 1;
  else if (fraction <= 2) niceFraction = 2;
  else if (fraction <= 5) niceFraction = 5;
  else niceFraction = 10;
  return niceFraction * 10 ** exponent;
}


function niceAxis(minValue, maxValue) {
  const range = maxValue - minValue || Math.max(Math.abs(maxValue), 1);
  const majorUnit = niceNumber(range / 5, true);
  let min = Math.floor(minValue / majorUnit) * majorUnit;
  let max = Math.ceil(maxValue / majorUnit) * majorUnit;
  if (minValue >= 0) min = 0;
  if (max === min) max = min + majorUnit;
  return { min, max, majorUnit };
}


const COLORS = {
  canvas: "#FFFFFF",
  ink: "#000000",
  muted: "#5E646D",
  panel: "#F2F2F2",
  rule: "#B8BCC4",
  grid: "#EDEDED",
  accent: "#E45756",
  accentDark: "#C63D3C",
};

const PALETTE = [
  "#E45756",
  "#3D8DFF",
  "#33CCCC",
  "#2A9D66",
  "#6F7782",
  "#9C6ADE",
  "#F28E2B",
  "#156082",
];


function addText(slide, name, textValue, position, style = {}) {
  const box = slide.shapes.add({
    geometry: "textbox",
    name,
    position,
    fill: "none",
    line: { style: "solid", fill: "none", width: 0 },
  });
  box.text = textValue;
  box.text.style = {
    typeface: "Microsoft YaHei",
    fontSize: 18,
    color: COLORS.ink,
    verticalAlignment: "top",
    ...style,
  };
  return box;
}


function addMetricCard(slide, { name, top, value, label, accent = false }) {
  slide.shapes.add({
    geometry: "roundRect",
    name: `${name}-panel`,
    position: { left: 954, top, width: 285, height: 132 },
    fill: accent ? "#FCEDEC" : COLORS.panel,
    line: { style: "solid", fill: accent ? COLORS.accent : COLORS.panel, width: 1 },
    borderRadius: "rounded-xl",
  });
  addText(
    slide,
    `${name}-value`,
    value,
    { left: 982, top: top + 20, width: 230, height: 48 },
    { fontSize: 34, bold: true, color: accent ? COLORS.accentDark : COLORS.ink },
  );
  addText(
    slide,
    `${name}-label`,
    label,
    { left: 982, top: top + 77, width: 230, height: 44 },
    { fontSize: 16, color: COLORS.muted },
  );
}


async function writeBlob(filePath, blob) {
  await fs.writeFile(filePath, new Uint8Array(await blob.arrayBuffer()));
}


async function main() {
  const args = parseArgs(process.argv.slice(2));
  for (const required of ["data", "output", "artifact-tool", "preview-dir"]) {
    if (!args[required]) throw new Error(`Missing --${required}`);
  }
  const entrypoint = artifactEntrypoint(args["artifact-tool"]);
  const { Presentation, PresentationFile } = await import(pathToFileURL(entrypoint).href);
  const payload = JSON.parse(await fs.readFile(args.data, "utf8"));
  const outputPath = path.resolve(args.output);
  const previewDir = path.resolve(args["preview-dir"]);
  await fs.mkdir(path.dirname(outputPath), { recursive: true });
  await fs.mkdir(previewDir, { recursive: true });

  const datasets = payload.datasets;
  if (!Array.isArray(datasets) || datasets.length === 0) throw new Error("No datasets provided");
  const categories = payload.voltage_v.map((value) => Number(value).toFixed(1));
  const allValues = datasets.flatMap((item) => item.current_values);
  const axis = niceAxis(Math.min(...allValues), Math.max(...allValues));
  const chunks = [];
  for (let index = 0; index < datasets.length; index += 5) chunks.push(datasets.slice(index, index + 5));

  const presentation = Presentation.create({ slideSize: { width: 1280, height: 720 } });
  for (let chunkIndex = 0; chunkIndex < chunks.length; chunkIndex += 1) {
    const chunk = chunks[chunkIndex];
    const slide = presentation.slides.add();
    slide.background.fill = COLORS.canvas;
    const pageSuffix = chunks.length > 1 ? ` · ${chunkIndex + 1}/${chunks.length}` : "";
    addText(
      slide,
      `title-${chunkIndex + 1}`,
      `${payload.report_title}${pageSuffix}`,
      { left: 41, top: 34, width: 1198, height: 64 },
      { fontSize: 42, bold: true, color: COLORS.ink, autoFit: "shrinkText" },
    );
    addText(
      slide,
      `subtitle-${chunkIndex + 1}`,
      `${categories[0]}–${categories.at(-1)} V 线性扫描  ·  ${Number(payload.voltage_step_v).toFixed(1)} V/step  ·  ${datasets.length} 条曲线`,
      { left: 43, top: 98, width: 900, height: 29 },
      { fontSize: 16, color: COLORS.muted },
    );

    slide.charts.add("line", {
      position: { left: 36, top: 132, width: 884, height: 500 },
      categories,
      series: chunk.map((item, index) => ({
        name: item.label,
        categories,
        values: item.current_values,
        line: { style: "solid", width: index === 0 ? 3.5 : 2.5, fill: PALETTE[index % PALETTE.length] },
        marker: { symbol: "circle", size: index === 0 ? 7 : 5 },
      })),
      hasLegend: true,
      legend: { position: "bottom", overlay: false, textStyle: { fontSize: 11, fill: COLORS.ink } },
      chartFill: COLORS.canvas,
      chartLine: { style: "solid", width: 0, fill: COLORS.canvas },
      plotAreaFill: { type: "none" },
      plotAreaLine: { style: "solid", width: 0, fill: COLORS.canvas },
      xAxis: {
        visible: true,
        title: { text: "Voltage (V)", textStyle: { fontSize: 15, fill: COLORS.ink, bold: true } },
        majorGridlines: null,
        line: { style: "solid", width: 1, fill: COLORS.rule },
        textStyle: { typeface: "Arial", fontSize: 10, fill: COLORS.ink },
      },
      yAxis: {
        visible: true,
        title: { text: `Current (${payload.current_unit})`, textStyle: { fontSize: 15, fill: COLORS.ink, bold: true } },
        min: axis.min,
        max: axis.max,
        majorUnit: axis.majorUnit,
        numberFormatCode: axis.majorUnit < 1 ? "0.00" : "0",
        majorGridlines: { style: "solid", width: 1, fill: COLORS.grid },
        line: { style: "solid", width: 0, fill: COLORS.canvas },
        textStyle: { typeface: "Arial", fontSize: 11, fill: COLORS.ink },
      },
      lineOptions: { grouping: "standard" },
    });

    const highest = chunk.reduce((best, item) => item.summary.current_max > best.summary.current_max ? item : best);
    const chunkPoints = chunk.reduce((sum, item) => sum + item.summary.point_count, 0);
    const complianceEvents = chunk.reduce((sum, item) => sum + item.summary.compliance_event_count, 0);
    addText(
      slide,
      `method-note-${chunkIndex + 1}`,
      `本页 ${chunk.length} 条曲线\n步进 ${Number(payload.voltage_step_v).toFixed(1)} V\n最高：${highest.label}`,
      { left: 954, top: 151, width: 285, height: 112 },
      { fontSize: 18, color: COLORS.ink },
    );
    addMetricCard(slide, {
      name: `max-current-${chunkIndex + 1}`,
      top: 296,
      value: `${highest.summary.current_max.toFixed(2)} ${payload.current_unit}`,
      label: `${highest.label} 的最大电流`,
      accent: true,
    });
    addMetricCard(slide, {
      name: `compliance-${chunkIndex + 1}`,
      top: 452,
      value: `${complianceEvents} / ${chunkPoints}`,
      label: "触发 compliance 的点数",
    });

    const generated = new Date(payload.generated_at);
    const generatedLabel = Number.isNaN(generated.valueOf()) ? payload.generated_at : generated.toLocaleString("zh-CN", { hour12: false });
    addText(
      slide,
      `source-footnote-${chunkIndex + 1}`,
      `Source: ${datasets.length} TDMS file(s) · Generated ${generatedLabel}`,
      { left: 43, top: 668, width: 1050, height: 20 },
      { fontSize: 12, color: COLORS.muted },
    );
    addText(
      slide,
      `slide-number-${chunkIndex + 1}`,
      String(chunkIndex + 1),
      { left: 1184, top: 660, width: 54, height: 25 },
      { fontSize: 13, color: COLORS.ink, alignment: "right", verticalAlignment: "bottom" },
    );
  }

  for (const [index, slide] of presentation.slides.items.entries()) {
    const stem = `slide-${String(index + 1).padStart(2, "0")}`;
    await writeBlob(path.join(previewDir, `${stem}.png`), await presentation.export({ slide, format: "png", scale: 2 }));
    const layout = await slide.export({ format: "layout" });
    await fs.writeFile(path.join(previewDir, `${stem}.layout.json`), await layout.text(), "utf8");
  }
  const pptx = await PresentationFile.exportPptx(presentation);
  await pptx.save(outputPath);
  console.log(outputPath);
}


main().catch((error) => {
  console.error(error);
  process.exitCode = 1;
});
