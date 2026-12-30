using Frame_Core;
using HalconDotNet;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Mef_VisionFrame
{
    /// <summary>
    /// 生产数据分析（新版）。
    ///
    /// 数据来源：膜卷下的缺陷/尺寸过程数据 CSV + 图片目录 + 待检台账。
    /// 不依赖旧的 NG.csv；旧布局和新布局都能读。
    /// </summary>
    public sealed class Form_ProductionAnalysis : Form
    {
        private readonly string _dataRoot;
        private readonly TreeView _tree = new TreeView();
        private readonly DataGridView _grid = new DataGridView();
        private readonly ComboBox _stationFilter = new ComboBox();
        private readonly ComboBox _cameraFilter = new ComboBox();
        private readonly ComboBox _verdictFilter = new ComboBox();
        private readonly ComboBox _pluginFilter = new ComboBox();
        private readonly TextBox _keyword = new TextBox();
        private readonly Label _status = new Label();
        private readonly Label _previewInfo = new Label();
        private readonly HWindowControl _preview = new HWindowControl();
        private readonly Button _pendingButton = new Button();

        private HImage _currentImage;
        private ProductionRollInfo _currentRoll;
        private List<ProductionImageRecord> _all = new List<ProductionImageRecord>();
        private readonly List<ProductionImageRecord> _view = new List<ProductionImageRecord>();

        public Form_ProductionAnalysis(string dataRoot)
        {
            _dataRoot = dataRoot;
            Text = "数据分析";
            Width = 1280;
            Height = 820;
            StartPosition = FormStartPosition.CenterScreen;
            BuildUi();
            FormStylingHook.Style(this);
            LoadRolls();
        }

        private void BuildUi()
        {
            Panel top = new Panel { Dock = DockStyle.Top, Height = 42, Padding = new Padding(6) };
            AddLabel(top, "工位", 6);
            AddCombo(top, _stationFilter, 44, 110);
            AddLabel(top, "相机", 160);
            AddCombo(top, _cameraFilter, 198, 110);
            AddLabel(top, "判定", 314);
            AddCombo(top, _verdictFilter, 352, 100);
            AddLabel(top, "插件", 458);
            AddCombo(top, _pluginFilter, 496, 140);
            AddLabel(top, "关键字", 642);
            _keyword.SetBounds(692, 9, 160, 24);
            top.Controls.Add(_keyword);
            Button filter = new Button { Text = "筛选", Left = 860, Top = 8, Width = 60, Height = 26 };
            filter.Click += delegate { ApplyFilter(); };
            top.Controls.Add(filter);
            _pendingButton.Text = "待检处置";
            _pendingButton.SetBounds(928, 8, 90, 26);
            _pendingButton.Enabled = false;
            _pendingButton.Click += delegate { OpenPendingReview(); };
            top.Controls.Add(_pendingButton);

            Button export = new Button { Text = "导出", Left = 1026, Top = 8, Width = 60, Height = 26 };
            export.Click += delegate { ExportCurrent(); };
            top.Controls.Add(export);

            SplitContainer main = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterDistance = 300
            };
            main.Panel1.Controls.Add(_tree);
            _tree.Dock = DockStyle.Fill;
            _tree.AfterSelect += Tree_AfterSelect;

            SplitContainer right = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterDistance = 430
            };
            right.Panel1.Controls.Add(_grid);

            _grid.Dock = DockStyle.Fill;
            _grid.ReadOnly = true;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.MultiSelect = false;
            _grid.AutoGenerateColumns = false;
            AddColumn("时间", 130);
            AddColumn("工位", 80);
            AddColumn("相机", 80);
            AddColumn("帧号", 80);
            AddColumn("片号", 70);
            AddColumn("流", 80);
            AddColumn("判定", 70);
            AddColumn("插件", 120);
            AddColumn("分类", 120);
            AddColumn("路径", 420);
            AddColumn("状态", 70);
            _grid.SelectionChanged += delegate { PreviewSelected(); };
            _grid.CellDoubleClick += delegate { PreviewSelected(); };

            Panel previewPanel = new Panel { Dock = DockStyle.Fill };
            _previewInfo.Dock = DockStyle.Top;
            _previewInfo.Height = 24;
            _previewInfo.Text = "选择一行预览图片";
            _preview.Dock = DockStyle.Fill;
            previewPanel.Controls.Add(_preview);
            previewPanel.Controls.Add(_previewInfo);
            right.Panel2.Controls.Add(previewPanel);
            main.Panel2.Controls.Add(right);

            _status.Dock = DockStyle.Bottom;
            _status.Height = 24;
            _status.Text = "就绪";

            Controls.Add(main);
            Controls.Add(top);
            Controls.Add(_status);
        }

        private static void AddLabel(Control parent, string text, int left)
        {
            parent.Controls.Add(new Label
            {
                Text = text,
                Left = left,
                Top = 13,
                Width = 36,
                AutoSize = false
            });
        }

        private static void AddCombo(Control parent, ComboBox combo, int left, int width)
        {
            combo.DropDownStyle = ComboBoxStyle.DropDownList;
            combo.SetBounds(left, 8, width, 24);
            parent.Controls.Add(combo);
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

        private void LoadRolls()
        {
            _tree.BeginUpdate();
            _tree.Nodes.Clear();
            TreeNode root = new TreeNode("生产数据");
            root.Tag = null;
            _tree.Nodes.Add(root);

            try
            {
                List<ProductionRollInfo> rolls = ProductionDataIndex.Scan(_dataRoot);
                foreach (ProductionRollInfo roll in rolls)
                {
                    TreeNode node = new TreeNode(roll.DisplayName);
                    node.Tag = roll;
                    root.Nodes.Add(node);
                }
                root.Expand();
                _status.Text = "膜卷 " + rolls.Count + " 个";
            }
            catch (Exception ex)
            {
                _status.Text = "扫描失败：" + ex.Message;
            }
            _tree.EndUpdate();
        }

        private async void Tree_AfterSelect(object sender, TreeViewEventArgs e)
        {
            ProductionRollInfo roll = e.Node == null ? null : e.Node.Tag as ProductionRollInfo;
            if (roll == null) return;

            _currentRoll = roll;
            _pendingButton.Enabled = roll.IsNewLayout &&
                File.Exists(Path.Combine(roll.Path, PendingReviewLedger.CreatedFileName));
            Cursor = Cursors.WaitCursor;
            _status.Text = "加载中：" + roll.DisplayName;

            try
            {
                List<ProductionImageRecord> list = await Task.Run(() => RollDataLoader.Load(roll));
                _all = list;
                PopulateFilters();
                ApplyFilter();
                _status.Text = "记录 " + _all.Count + " 条（" + roll.DisplayName + "）";
            }
            catch (Exception ex)
            {
                _status.Text = "加载失败：" + ex.Message;
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        private void PopulateFilters()
        {
            FillCombo(_stationFilter, "全部工位", Distinct(v => v.Station));
            FillCombo(_cameraFilter, "全部相机", Distinct(v => v.Camera));
            FillCombo(_verdictFilter, "全部判定", Distinct(v => v.Verdict));
            FillCombo(_pluginFilter, "全部插件", Distinct(v => v.Plugin));
        }

        private List<string> Distinct(Func<ProductionImageRecord, string> selector)
        {
            List<string> values = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ProductionImageRecord record in _all)
            {
                string value = selector(record);
                if (!string.IsNullOrEmpty(value) && seen.Add(value)) values.Add(value);
            }
            values.Sort(StringComparer.OrdinalIgnoreCase);
            return values;
        }

        private static void FillCombo(ComboBox combo, string allText, List<string> values)
        {
            combo.Items.Clear();
            combo.Items.Add(allText);
            foreach (string value in values) combo.Items.Add(value);
            combo.SelectedIndex = 0;
        }

        private void ApplyFilter()
        {
            string station = Selected(_stationFilter, "全部工位");
            string camera = Selected(_cameraFilter, "全部相机");
            string verdict = Selected(_verdictFilter, "全部判定");
            string plugin = Selected(_pluginFilter, "全部插件");
            string keyword = _keyword.Text.Trim();

            _view.Clear();
            foreach (ProductionImageRecord record in _all)
            {
                if (!Matches(record.Station, station, "全部工位")) continue;
                if (!Matches(record.Camera, camera, "全部相机")) continue;
                if (!Matches(record.Verdict, verdict, "全部判定")) continue;
                if (!Matches(record.Plugin, plugin, "全部插件")) continue;

                if (keyword.Length > 0)
                {
                    string haystack = (record.ClassName ?? "") + " " + (record.ImagePath ?? "") + " " +
                                      record.FrameId + " " + record.ProductId;
                    if (haystack.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0) continue;
                }

                _view.Add(record);
                if (_view.Count >= 5000) break;
            }

            _grid.Rows.Clear();
            foreach (ProductionImageRecord record in _view)
            {
                string state = record.ReviewState;
                if (!record.HasImage)
                {
                    // 尺寸工位不产小图，路径为空属正常，不算缺失
                    string flag = string.IsNullOrEmpty(record.ImagePath) ? "无小图" : "缺失";
                    state = string.IsNullOrEmpty(state) ? flag : state + "/" + flag;
                }

                _grid.Rows.Add(
                    record.Time == DateTime.MinValue ? "" : record.Time.ToString("yyyy-MM-dd HH:mm:ss.fff"),
                    record.Station,
                    record.Camera,
                    record.FrameText,
                    record.ProductId > 0 ? record.ProductId.ToString() : "",
                    record.Stream,
                    record.Verdict,
                    record.Plugin,
                    record.ClassName,
                    record.ImagePath,
                    state);
            }

            _status.Text = "显示 " + _view.Count + " / " + _all.Count + " 条";
        }

        private static string Selected(ComboBox combo, string allText)
        {
            return combo.SelectedItem == null ? allText : combo.SelectedItem.ToString();
        }

        private static bool Matches(string value, string filter, string allText)
        {
            if (filter == allText || string.IsNullOrEmpty(filter)) return true;
            return string.Equals(value, filter, StringComparison.OrdinalIgnoreCase);
        }

        private void ExportCurrent()
        {
            if (_view.Count == 0)
            {
                MessageBox.Show("当前筛选结果为空。", "导出", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (SaveFileDialog dialog = new SaveFileDialog
            {
                Filter = "CSV 文件|*.csv",
                FileName = "生产数据分析_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                try
                {
                    using (StreamWriter writer = new StreamWriter(dialog.FileName, false, new UTF8Encoding(true)))
                    {
                        writer.WriteLine("时间,工位,相机,帧号,片号,流,判定,插件,分类,路径,状态");
                        foreach (ProductionImageRecord record in _view)
                        {
                            writer.WriteLine(string.Join(",",
                                EscapeCsv(record.Time == DateTime.MinValue ? "" : record.Time.ToString("yyyy-MM-dd HH:mm:ss.fff")),
                                EscapeCsv(record.Station),
                                EscapeCsv(record.Camera),
                                record.FrameId.ToString(),
                                record.ProductId.ToString(),
                                EscapeCsv(record.Stream),
                                EscapeCsv(record.Verdict),
                                EscapeCsv(record.Plugin),
                                EscapeCsv(record.ClassName),
                                EscapeCsv(record.ImagePath),
                                EscapeCsv(record.ReviewState)));
                        }
                    }
                    _status.Text = "已导出 " + _view.Count + " 条：" + dialog.FileName;
                }
                catch (Exception ex)
                {
                    MessageBox.Show("导出失败：" + ex.Message, "导出", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private static string EscapeCsv(string value)
        {
            if (value == null) return "";
            if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0) return value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        private void PreviewSelected()
        {
            if (_grid.SelectedRows.Count == 0) return;
            DataGridViewRow row = _grid.SelectedRows[0];
            if (row.Index < 0 || row.Index >= _view.Count) return;

            ProductionImageRecord record = _view[row.Index];
            ShowImage(record);
        }

        private void ShowImage(ProductionImageRecord record)
        {
            try
            {
                _preview.HalconWindow.ClearWindow();
                if (_currentImage != null)
                {
                    _currentImage.Dispose();
                    _currentImage = null;
                }

                if (record == null || string.IsNullOrEmpty(record.ImagePath))
                {
                    _previewInfo.Text = "该记录无对应小图";
                    return;
                }
                if (!File.Exists(record.ImagePath))
                {
                    _previewInfo.Text = "图片不存在或已被清理：" + record.ImagePath;
                    return;
                }

                _currentImage = new HImage(record.ImagePath);
                HTuple width, height;
                HOperatorSet.GetImageSize(_currentImage, out width, out height);
                _preview.HalconWindow.SetPart(0, 0, height.I - 1, width.I - 1);
                _preview.HalconWindow.DispObj(_currentImage);
                _previewInfo.Text = record.ImagePath;
            }
            catch (Exception ex)
            {
                _previewInfo.Text = "预览失败：" + ex.Message;
            }
        }

        private void OpenPendingReview()
        {
            if (_currentRoll == null) return;
            using (Form_PendingReview form = new Form_PendingReview(_currentRoll))
            {
                form.ShowDialog(this);
            }
            Tree_AfterSelect(_tree, new TreeViewEventArgs(_tree.SelectedNode));
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_currentImage != null)
            {
                _currentImage.Dispose();
                _currentImage = null;
            }
            base.OnFormClosed(e);
        }
    }
}
