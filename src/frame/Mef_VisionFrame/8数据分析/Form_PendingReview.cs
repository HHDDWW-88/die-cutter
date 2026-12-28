using Frame_Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace Mef_VisionFrame
{
    /// <summary>
    /// 待检处置：按“帧 + 相机”把待检图复检为 OK/NG/忽略，
    /// 移动文件并追加处置台账。只对带待检台账的新卷开放。
    /// </summary>
    public sealed class Form_PendingReview : Form
    {
        private readonly ProductionRollInfo _roll;
        /// <summary>图片根；新结构与 CSV/台账根分属不同类型目录，旧卷回退到 _roll.Path。</summary>
        private string ImageRoot
        {
            get { return string.IsNullOrEmpty(_roll.ImageRootPath) ? _roll.Path : _roll.ImageRootPath; }
        }
        private readonly PendingReviewLedger _ledger = new PendingReviewLedger();
        private readonly DataGridView _grid = new DataGridView();
        private readonly Label _status = new Label();
        private List<PendingReviewRecord> _records = new List<PendingReviewRecord>();

        public Form_PendingReview(ProductionRollInfo roll)
        {
            _roll = roll;
            _ledger.Load(_roll.Path);

            Text = "待检处置 - " + _roll.DisplayName;
            Width = 980;
            Height = 620;
            StartPosition = FormStartPosition.CenterParent;
            BuildUi();
            FormStylingHook.Style(this);
            Reload();
        }

        private void BuildUi()
        {
            Panel bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(6) };
            Button ok = MakeButton("复检OK", 6, delegate { DisposeSelected("复检OK", "复检OK"); });
            Button ng = MakeButton("复检NG", 106, delegate { DisposeSelected("复检NG", "复检NG"); });
            Button ignore = MakeButton("忽略", 206, delegate { DisposeSelected("忽略", "已忽略"); });
            Button refresh = MakeButton("刷新", 306, delegate { Reload(); });
            Button close = MakeButton("关闭", 386, delegate { Close(); });
            bottom.Controls.Add(ok);
            bottom.Controls.Add(ng);
            bottom.Controls.Add(ignore);
            bottom.Controls.Add(refresh);
            bottom.Controls.Add(close);

            _status.Dock = DockStyle.Top;
            _status.Height = 24;

            _grid.Dock = DockStyle.Fill;
            _grid.ReadOnly = true;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.MultiSelect = false;
            _grid.AutoGenerateColumns = false;
            AddColumn("记录ID", 200);
            AddColumn("相机", 90);
            AddColumn("帧号", 90);
            AddColumn("片号", 80);
            AddColumn("插件", 140);
            AddColumn("分类", 160);
            AddColumn("状态", 80);
            AddColumn("图片路径", 300);

            Controls.Add(_grid);
            Controls.Add(_status);
            Controls.Add(bottom);
        }

        private Button MakeButton(string text, int left, EventHandler click)
        {
            Button button = new Button { Text = text, Left = left, Top = 8, Width = 90, Height = 28 };
            button.Click += click;
            return button;
        }

        private void AddColumn(string header, int width)
        {
            _grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = header,
                Width = width,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
        }

        private void Reload()
        {
            _records = _ledger.GetUnresolved();
            _grid.Rows.Clear();
            foreach (PendingReviewRecord record in _records)
            {
                _grid.Rows.Add(
                    record.RecordId,
                    record.Camera,
                    record.FrameId,
                    record.ProductId,
                    record.Plugins,
                    record.Classes,
                    "待处置",
                    record.ImagePaths);
            }
            _status.Text = "未处置待检 " + _records.Count + " 条";
        }

        private void DisposeSelected(string action, string targetDirName)
        {
            if (_grid.SelectedRows.Count == 0) return;
            int index = _grid.SelectedRows[0].Index;
            if (index < 0 || index >= _records.Count) return;

            PendingReviewRecord record = _records[index];

            // 与磁盘清理共用数据根锁，避免移动文件时被清理线程当成旧图删除
            lock (ImageStorageLock.Get(Project.Instance.paramPathSet.initProdDataPath))
            {
                DisposeRecord(record, action, targetDirName);
            }
            Reload();
        }

        private void DisposeRecord(PendingReviewRecord record, string action, string targetDirName)
        {
            List<string> files = CollectFiles(record);
            List<string> newPaths = new List<string>();
            List<string> errors = new List<string>();

            string fallbackActionDir = Path.Combine(ImageRoot, record.Camera ?? "", targetDirName);

            _ledger.AppendDisposition(new PendingDispositionRecord
            {
                RecordId = record.RecordId,
                DisposedAt = DateTime.Now.ToString("yyyy-MM-dd_HH:mm:ss_fff"),
                Action = action,
                Operator = Environment.UserName,
                OldPaths = string.Join("|", files.ToArray()),
                NewPaths = "",
                Result = "处理中",
                Remark = ""
            });

            if (files.Count == 0)
            {
                _ledger.AppendDisposition(new PendingDispositionRecord
                {
                    RecordId = record.RecordId,
                    DisposedAt = DateTime.Now.ToString("yyyy-MM-dd_HH:mm:ss_fff"),
                    Action = action,
                    Operator = Environment.UserName,
                    OldPaths = "",
                    NewPaths = "",
                    Result = "成功",
                    Remark = "无图片文件"
                });
                return;
            }

            if (files.Count > 0)
            {
                foreach (string file in files)
                {
                    try
                    {
                        // 尺寸工位三路相机各有自己的待检目录，按文件实际所在相机归档
                        string actionDir = ResolveActionDirectory(file, targetDirName, fallbackActionDir);
                        Directory.CreateDirectory(actionDir);

                        string target = Path.Combine(actionDir, Path.GetFileName(file));
                        if (File.Exists(target))
                        {
                            target = Path.Combine(actionDir,
                                Path.GetFileNameWithoutExtension(file) + "_" +
                                DateTime.Now.ToString("HHmmssfff") + Path.GetExtension(file));
                        }
                        File.Move(file, target);
                        newPaths.Add(target);
                    }
                    catch (Exception ex)
                    {
                        errors.Add(Path.GetFileName(file) + "：" + ex.Message);
                    }
                }
            }

            string result = errors.Count == 0 ? "成功" : "失败";
            _ledger.AppendDisposition(new PendingDispositionRecord
            {
                RecordId = record.RecordId,
                DisposedAt = DateTime.Now.ToString("yyyy-MM-dd_HH:mm:ss_fff"),
                Action = action,
                Operator = Environment.UserName,
                OldPaths = string.Join("|", files.ToArray()),
                NewPaths = string.Join("|", newPaths.ToArray()),
                Result = result,
                Remark = errors.Count == 0 ? "" : string.Join(";", errors.ToArray())
            });
        }

        /// <summary>台账里的缺陷小图路径 + 待检目录按帧号扫描到的整图。</summary>
        private List<string> CollectFiles(PendingReviewRecord record)
        {
            List<string> files = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (!string.IsNullOrEmpty(record.ImagePaths))
            {
                foreach (string file in record.ImagePaths.Split('|'))
                {
                    if (string.IsNullOrWhiteSpace(file) || !File.Exists(file)) continue;
                    if (seen.Add(file)) files.Add(file);
                }
            }

            List<string> pendingDirs = new List<string>();
            HashSet<string> seenDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 新卷图片在“生产图片”根下；兼容早期没有该根的新卷
            string[] imageRoots =
            {
                ImageRoot,
                Path.Combine(ImageRoot, ImageStorageLayout.ImageRootFolderName)
            };

            foreach (string imageRoot in imageRoots)
            {
                string cameraPendingNew = Path.Combine(imageRoot, record.Camera ?? "", "待检");
                if (Directory.Exists(cameraPendingNew) && seenDirs.Add(cameraPendingNew)) pendingDirs.Add(cameraPendingNew);
                string pendingDir = Path.Combine(imageRoot, record.Station ?? "", record.Camera ?? "", "待检");
                if (Directory.Exists(pendingDir) && seenDirs.Add(pendingDir)) pendingDirs.Add(pendingDir);

                // 尺寸工位三路相机各有待检目录，台账里只记了一个相机名
                if (!string.Equals(record.Station, "尺寸工位", StringComparison.OrdinalIgnoreCase)) continue;

                try
                {
                    string stationDir = Path.Combine(imageRoot, "尺寸工位");
                    foreach (string cameraDir in Directory.GetDirectories(stationDir))
                    {
                        string cameraPending = Path.Combine(cameraDir, "待检");
                        if (Directory.Exists(cameraPending) && seenDirs.Add(cameraPending))
                            pendingDirs.Add(cameraPending);
                    }
                }
                catch
                {
                }
            }

            string[] prefixes =
            {
                record.FrameId.ToString("D8") + "_",
                record.FrameId.ToString("D5") + "_",
                record.FrameId + "_"
            };

            foreach (string dir in pendingDirs)
            {
                foreach (string prefix in prefixes)
                {
                    try
                    {
                        foreach (string file in Directory.GetFiles(dir, prefix + "*", SearchOption.AllDirectories))
                        {
                            if (!ImageFileExtensions.IsImage(file)) continue;
                            if (seen.Add(file)) files.Add(file);
                        }
                    }
                    catch
                    {
                    }
                }
            }

            return files;
        }

        /// <summary>按文件实际路径取目标判定目录，保证尺寸三路各自归档。</summary>
        private string ResolveActionDirectory(string file, string actionName, string fallback)
        {
            try
            {
                string root = ImageRoot.TrimEnd('\\');
                if (file.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                {
                    string relative = file.Substring(root.Length).TrimStart('\\');
                    string[] parts = relative.Split('\\');

                    int offset = 0;
                    if (parts.Length > 0 &&
                        string.Equals(parts[0], ImageStorageLayout.ImageRootFolderName, StringComparison.OrdinalIgnoreCase))
                    {
                        offset = 1;
                    }

                    if (parts.Length >= offset + 1)
                    {
                        string imageRoot = offset == 1
                            ? Path.Combine(ImageRoot, ImageStorageLayout.ImageRootFolderName)
                            : ImageRoot;
                        // 旧卷：工位\相机\判定；新卷：相机\判定（不分工位）
                        if (IsStationDirectory(parts[offset]) && parts.Length >= offset + 2)
                            return Path.Combine(imageRoot, parts[offset], parts[offset + 1], actionName);
                        return Path.Combine(imageRoot, parts[offset], actionName);
                    }
                }
            }
            catch
            {
            }
            return fallback;
        }

        private static bool IsStationDirectory(string name)
        {
            return name == "线扫工位" || name == "尺寸工位" || name == "裁切工位";
        }
    }
}
