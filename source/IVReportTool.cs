using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace IVReportTool
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args != null && args.Length == 2 && args[0] == "--self-test")
            {
                using (var form = new MainForm(new string[0]))
                {
                    var backend = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "backend", "IVReportBackend.exe");
                    File.WriteAllText(
                        args[1],
                        "UI_OK=true\r\nBACKEND_OK=" + File.Exists(backend) + "\r\nSIZE=" + form.Size.Width + "x" + form.Size.Height,
                        Encoding.UTF8
                    );
                }
                return;
            }
            Application.Run(new MainForm(args));
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly ListBox fileList = new ListBox();
        private readonly TextBox reportName = new TextBox();
        private readonly TextBox outputFolder = new TextBox();
        private readonly Label status = new Label();
        private readonly ProgressBar progress = new ProgressBar();
        private readonly Button generateButton = new Button();
        private readonly HashSet<string> selectedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public MainForm(string[] startupPaths)
        {
            Text = "NI 4139 IV 对比报告工具  v1.0.0";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(820, 630);
            Size = new Size(940, 700);
            Font = new Font("Microsoft YaHei UI", 9F);
            AllowDrop = true;
            DragEnter += OnDragEnter;
            DragDrop += OnDragDrop;

            BuildInterface();
            if (startupPaths != null && startupPaths.Length > 0)
            {
                Shown += delegate { AddInputs(startupPaths); };
            }
        }

        private void BuildInterface()
        {
            var title = new Label
            {
                Text = "NI 4139 IV 对比报告工具",
                Font = new Font("Microsoft YaHei UI", 22F, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(22, 18)
            };
            Controls.Add(title);

            var subtitle = new Label
            {
                Text = "拖入一个或多个文件夹 / TDMS 文件，自动生成可编辑 PPTX 和对比数据 CSV。",
                ForeColor = Color.FromArgb(94, 100, 109),
                AutoSize = true,
                Location = new Point(25, 63)
            };
            Controls.Add(subtitle);

            var dropPanel = new Panel
            {
                Location = new Point(24, 92),
                Size = new Size(ClientSize.Width - 48, 112),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Color.FromArgb(234, 247, 247),
                BorderStyle = BorderStyle.FixedSingle,
                AllowDrop = true
            };
            dropPanel.DragEnter += OnDragEnter;
            dropPanel.DragDrop += OnDragDrop;
            dropPanel.Controls.Add(new Label
            {
                Text = "把文件夹或 .tdms 文件拖到这里\r\n也可以使用下方按钮添加",
                Font = new Font("Microsoft YaHei UI", 14F),
                ForeColor = Color.FromArgb(32, 90, 99),
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                AllowDrop = true
            });
            foreach (Control child in dropPanel.Controls)
            {
                child.DragEnter += OnDragEnter;
                child.DragDrop += OnDragDrop;
            }
            Controls.Add(dropPanel);

            var addFiles = MakeButton("添加 TDMS 文件", 24, 216, 132);
            addFiles.Click += delegate { PickFiles(); };
            Controls.Add(addFiles);
            var addFolder = MakeButton("添加文件夹", 164, 216, 112);
            addFolder.Click += delegate { PickFolder(); };
            Controls.Add(addFolder);
            var remove = MakeButton("移除选中", 284, 216, 100);
            remove.Click += delegate { RemoveSelected(); };
            Controls.Add(remove);
            var clear = MakeButton("清空", 392, 216, 78);
            clear.Click += delegate { ClearFiles(); };
            Controls.Add(clear);

            fileList.Location = new Point(24, 254);
            fileList.Size = new Size(ClientSize.Width - 48, 205);
            fileList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            fileList.HorizontalScrollbar = true;
            fileList.SelectionMode = SelectionMode.MultiExtended;
            fileList.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Delete) RemoveSelected();
            };
            Controls.Add(fileList);

            var options = new GroupBox
            {
                Text = "输出设置",
                Location = new Point(24, 472),
                Size = new Size(ClientSize.Width - 48, 112),
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };
            Controls.Add(options);

            options.Controls.Add(new Label { Text = "报告名称", AutoSize = true, Location = new Point(16, 28) });
            reportName.Location = new Point(90, 24);
            reportName.Size = new Size(options.Width - 110, 26);
            reportName.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            reportName.Text = "IV曲线对比报告_" + DateTime.Now.ToString("yyyyMMdd_HHmm");
            options.Controls.Add(reportName);

            options.Controls.Add(new Label { Text = "输出文件夹", AutoSize = true, Location = new Point(16, 67) });
            outputFolder.Location = new Point(90, 63);
            outputFolder.Size = new Size(options.Width - 190, 26);
            outputFolder.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            outputFolder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "IV Reports");
            options.Controls.Add(outputFolder);
            var browse = new Button
            {
                Text = "浏览…",
                Location = new Point(options.Width - 90, 61),
                Size = new Size(72, 29),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            browse.Click += delegate { PickOutput(); };
            options.Controls.Add(browse);

            progress.Location = new Point(24, ClientSize.Height - 49);
            progress.Size = new Size(190, 20);
            progress.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            progress.Style = ProgressBarStyle.Marquee;
            progress.MarqueeAnimationSpeed = 0;
            Controls.Add(progress);

            status.Text = "拖入文件夹或 TDMS 文件开始";
            status.ForeColor = Color.FromArgb(94, 100, 109);
            status.AutoEllipsis = true;
            status.Location = new Point(224, ClientSize.Height - 52);
            status.Size = new Size(ClientSize.Width - 420, 28);
            status.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            status.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(status);

            generateButton.Text = "生成对比报告";
            generateButton.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            generateButton.Location = new Point(ClientSize.Width - 164, ClientSize.Height - 58);
            generateButton.Size = new Size(140, 36);
            generateButton.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            generateButton.Click += async delegate { await GenerateAsync(); };
            Controls.Add(generateButton);
        }

        private Button MakeButton(string text, int x, int y, int width)
        {
            return new Button { Text = text, Location = new Point(x, y), Size = new Size(width, 30) };
        }

        private void OnDragEnter(object sender, DragEventArgs e)
        {
            e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private void OnDragDrop(object sender, DragEventArgs e)
        {
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths != null) AddInputs(paths);
        }

        private void PickFiles()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Filter = "TDMS files (*.tdms)|*.tdms|All files (*.*)|*.*";
                dialog.Multiselect = true;
                if (dialog.ShowDialog(this) == DialogResult.OK) AddInputs(dialog.FileNames);
            }
        }

        private void PickFolder()
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择包含 TDMS 文件的文件夹";
                dialog.ShowNewFolderButton = false;
                if (dialog.ShowDialog(this) == DialogResult.OK) AddInputs(new[] { dialog.SelectedPath });
            }
        }

        private void PickOutput()
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择报告输出文件夹";
                dialog.SelectedPath = outputFolder.Text;
                if (dialog.ShowDialog(this) == DialogResult.OK) outputFolder.Text = dialog.SelectedPath;
            }
        }

        private void AddInputs(IEnumerable<string> paths)
        {
            int added = 0;
            foreach (var raw in paths)
            {
                try
                {
                    if (Directory.Exists(raw))
                    {
                        foreach (var file in Directory.GetFiles(raw, "*.tdms", SearchOption.AllDirectories))
                        {
                            if (selectedFiles.Add(Path.GetFullPath(file))) added++;
                        }
                    }
                    else if (File.Exists(raw) && string.Equals(Path.GetExtension(raw), ".tdms", StringComparison.OrdinalIgnoreCase))
                    {
                        if (selectedFiles.Add(Path.GetFullPath(raw))) added++;
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, raw + "\r\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            RefreshFileList();
            status.Text = selectedFiles.Count > 0 ? "已选择 " + selectedFiles.Count + " 个 TDMS 文件" : "未找到 TDMS 文件";
            if (added == 0 && selectedFiles.Count > 0) status.Text = "所选文件已在列表中";
        }

        private void RefreshFileList()
        {
            fileList.BeginUpdate();
            fileList.Items.Clear();
            foreach (var file in selectedFiles.OrderBy(value => value, StringComparer.OrdinalIgnoreCase)) fileList.Items.Add(file);
            fileList.EndUpdate();
        }

        private void RemoveSelected()
        {
            var items = fileList.SelectedItems.Cast<string>().ToArray();
            foreach (var item in items) selectedFiles.Remove(item);
            RefreshFileList();
            status.Text = "已选择 " + selectedFiles.Count + " 个 TDMS 文件";
        }

        private void ClearFiles()
        {
            selectedFiles.Clear();
            RefreshFileList();
            status.Text = "拖入文件夹或 TDMS 文件开始";
        }

        private void SetBusy(bool busy)
        {
            generateButton.Enabled = !busy;
            progress.MarqueeAnimationSpeed = busy ? 30 : 0;
        }

        private async Task GenerateAsync()
        {
            if (selectedFiles.Count == 0)
            {
                MessageBox.Show(this, "请先拖入文件夹或 TDMS 文件。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (string.IsNullOrWhiteSpace(outputFolder.Text))
            {
                MessageBox.Show(this, "请选择输出文件夹。", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            SetBusy(true);
            status.Text = "正在启动报告生成器…";
            try
            {
                var result = await Task.Run(() => RunBackend(selectedFiles.ToArray(), outputFolder.Text, reportName.Text));
                if (result.ExitCode != 0)
                {
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.Error) ? "报告生成失败。" : result.Error);
                }
                status.Text = "报告生成完成";
                var answer = MessageBox.Show(
                    this,
                    "已生成：\r\n" + Path.GetFileName(result.Pptx) + "\r\n" + Path.GetFileName(result.Csv) + "\r\n\r\n是否打开输出文件夹？",
                    Text,
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information
                );
                if (answer == DialogResult.Yes)
                {
                    Process.Start("explorer.exe", QuoteArgument(Path.GetDirectoryName(result.Pptx)));
                }
            }
            catch (Exception ex)
            {
                status.Text = "生成失败，请查看提示";
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private BackendResult RunBackend(string[] files, string output, string name)
        {
            var backend = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "backend", "IVReportBackend.exe");
            if (!File.Exists(backend)) throw new FileNotFoundException("报告后端缺失", backend);
            Directory.CreateDirectory(output);

            var args = new List<string> { "--output-dir", Path.GetFullPath(output).TrimEnd('\\'), "--name", name };
            args.AddRange(files);
            var start = new ProcessStartInfo
            {
                FileName = backend,
                Arguments = string.Join(" ", args.Select(QuoteArgument)),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
            };
            var outputLines = new List<string>();
            var errorLines = new List<string>();
            using (var process = new Process { StartInfo = start })
            {
                process.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    lock (outputLines) outputLines.Add(e.Data);
                    if (e.Data.StartsWith("PROGRESS="))
                    {
                        var message = e.Data.Substring("PROGRESS=".Length);
                        BeginInvoke(new Action(delegate { status.Text = message; }));
                    }
                };
                process.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                {
                    if (e.Data != null) lock (errorLines) errorLines.Add(e.Data);
                };
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
                process.WaitForExit();
                process.WaitForExit();

                string pptx = outputLines.FirstOrDefault(line => line.StartsWith("RESULT_PPTX="));
                string csv = outputLines.FirstOrDefault(line => line.StartsWith("RESULT_CSV="));
                return new BackendResult
                {
                    ExitCode = process.ExitCode,
                    Pptx = pptx == null ? "" : pptx.Substring("RESULT_PPTX=".Length),
                    Csv = csv == null ? "" : csv.Substring("RESULT_CSV=".Length),
                    Error = string.Join(Environment.NewLine, errorLines)
                };
            }
        }

        private static string QuoteArgument(string value)
        {
            if (string.IsNullOrEmpty(value)) return "\"\"";
            if (value.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '\"' }) < 0) return value;
            var builder = new StringBuilder();
            builder.Append('\"');
            int backslashes = 0;
            foreach (char character in value)
            {
                if (character == '\\')
                {
                    backslashes++;
                    continue;
                }
                if (character == '\"')
                {
                    builder.Append('\\', backslashes * 2 + 1);
                    builder.Append('\"');
                    backslashes = 0;
                    continue;
                }
                builder.Append('\\', backslashes);
                builder.Append(character);
                backslashes = 0;
            }
            builder.Append('\\', backslashes * 2);
            builder.Append('\"');
            return builder.ToString();
        }

        private sealed class BackendResult
        {
            public int ExitCode;
            public string Pptx;
            public string Csv;
            public string Error;
        }
    }
}
