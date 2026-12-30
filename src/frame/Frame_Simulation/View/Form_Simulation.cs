using System;
using System.Drawing;
using System.Windows.Forms;
using FrameCommunity;
using Frame_Simulation;
using Frame_Simulation.Config;

namespace Frame_Simulation.View
{
    /// <summary>
    /// 仿真监控界面。非模态，可与主界面同时操作。
    ///
    /// 五金仿真：顶部工具条不变；下方左右分栏——左列三行是上线扫/下线扫/尺寸工位的
    /// 单帧视觉耗时折线图，右列保留原工位表（帧处理 + PLC 发送队列）与底部状态行。
    /// 激光仿真没有耗时数据源，保持原三列 + 单行底栏。
    ///
    /// 心跳不再写日志：顶部一个闪烁点，收包计数一变就翻转一次；
    /// 长时间不翻转即通讯断开，比翻滚动日志快得多。
    /// </summary>
    public partial class Form_Simulation : Form
    {
        private readonly SimulationRuntime _runtime;

        private NumericUpDown _numCapacity;
        private Label _labInterval;
        private Label _labPlc;
        private Panel _heartbeat;
        private Label _labCommon;
        private Button _btnPlcLink;
        private Button _btnTriggerStop;
        private Button _btnSimSave;
        private SimTimingChart[] _timingCharts;

        // 三列固定顺序：0=上线 1=下线 2=尺寸
        private readonly Label[] _stageLabels = new Label[3];
        private readonly Label[] _queueLabels = new Label[3];
        private readonly Label[] _titleLabels = new Label[3];
        private readonly bool[] _queuePaused = new bool[3];
        private readonly string[] _fallbackTitles = { "上线扫", "下线扫", "尺寸工位" };

        public Form_Simulation(SimulationRuntime runtime)
        {
            _runtime = runtime;

            Text = "仿真监控";
            StartPosition = FormStartPosition.CenterParent;
            // 五金多出三张耗时图，窗口放大；激光保持原尺寸与原字号。
            bool hasTiming = _runtime != null && _runtime.TimingProvider != null;
            Width = hasTiming ? 1440 : 1040;
            Height = hasTiming ? 820 : 620;
            if (hasTiming) MinimumSize = new Size(1200, 720);
            MinimizeBox = false;
            ShowInTaskbar = false;
            DoubleBuffered = true;

            BuildLayout();
            BindEvents();
        }

        private void BuildLayout()
        {
            if (_runtime != null && _runtime.TimingProvider != null)
            {
                Controls.Add(BuildSplitBody());
            }
            else
            {
                Controls.Add(BuildStationGrid());
                Controls.Add(BuildBottomBar());
            }

            Controls.Add(BuildTopBar());
        }

        /// <summary>五金仿真：左侧三张耗时图，右侧保留原工位表与底部状态行。</summary>
        private Control BuildSplitBody()
        {
            TableLayoutPanel split = new BufferedTableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(8, 2, 8, 2),
            };
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55F));
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45F));
            split.Controls.Add(BuildTimingPanel(), 0, 0);
            split.Controls.Add(BuildOriginalPanel(), 1, 0);
            return split;
        }

        private Control BuildTimingPanel()
        {
            TableLayoutPanel panel = new BufferedTableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(0, 0, 4, 0),
            };

            _timingCharts = new SimTimingChart[3];
            for (int i = 0; i < 3; i++)
            {
                panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F / 3));
                _timingCharts[i] = new SimTimingChart(_fallbackTitles[i] + " · 耗时对比")
                {
                    Dock = DockStyle.Fill,
                };
                panel.Controls.Add(_timingCharts[i], 0, i);
            }

            return panel;
        }

        private Control BuildOriginalPanel()
        {
            TableLayoutPanel panel = new BufferedTableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Padding = new Padding(4, 0, 0, 0),
            };
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
            panel.Controls.Add(BuildStationRows(), 0, 0);
            panel.Controls.Add(BuildStatusBar(), 0, 1);
            return panel;
        }

        /// <summary>
        /// 右列三行与左列三张图逐行对应：第一行上线扫+其PLC，第二行下线扫+其PLC，
        /// 第三行尺寸工位+其PLC。每行内部再左右各半，避免“整表上工位、下PLC”的错位。
        /// </summary>
        private Control BuildStationRows()
        {
            TableLayoutPanel rows = new BufferedTableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(0),
            };

            for (int i = 0; i < 3; i++)
            {
                rows.RowStyles.Add(new RowStyle(SizeType.Percent, 100F / 3));
                rows.Controls.Add(BuildStationRow(i), 0, i);
            }

            return rows;
        }

        private Control BuildStationRow(int index)
        {
            TableLayoutPanel row = new BufferedTableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(2),
                Padding = new Padding(0),
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));

            _titleLabels[index] = CreateTitle(_fallbackTitles[index] + " · 帧处理");
            _stageLabels[index] = CreateBody("—");
            _queueLabels[index] = CreateBody("—");

            row.Controls.Add(WrapWithTitle(_titleLabels[index], _stageLabels[index]), 0, 0);
            row.Controls.Add(WrapWithTitle(CreateTitle("PLC 发送队列"), _queueLabels[index]), 1, 0);
            return row;
        }

        private Panel BuildTopBar()
        {
            Panel top = new Panel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(12, 12, 12, 6) };

            Label labCap = new Label { Text = "仿真产能（片/分）：", AutoSize = true, Location = new Point(12, 17) };
            _numCapacity = new NumericUpDown
            {
                Location = new Point(150, 13),
                Width = 90,
                Minimum = 1,
                Maximum = SimulationConfig.MaxCapacityPerMinute,
                Value = _runtime == null
                    ? SimulationConfig.DefaultCapacityPerMinute
                    : Math.Max(1, _runtime.Config.CapacityPerMinute)
            };

            Button btnApply = new Button { Text = "应用", Location = new Point(250, 12), Width = 70 };
            btnApply.Click += (s, e) => ApplyCapacity();

            _labInterval = new Label { AutoSize = true, Location = new Point(336, 17), ForeColor = Color.DimGray };
            _labPlc = new Label { AutoSize = true, Location = new Point(480, 17), ForeColor = Color.DimGray };

            Label labBeat = new Label { Text = "心跳", AutoSize = true, Location = new Point(700, 17), ForeColor = Color.DimGray };
            _heartbeat = new Panel
            {
                Location = new Point(744, 12),
                Size = new Size(16, 16),
                BackColor = Color.Gainsboro,
                BorderStyle = BorderStyle.FixedSingle,
            };

            // 仅五金仿真注入了 PLC 链路开关；激光没有业务 PLC 通道，不显示该按钮。
            if (_runtime != null && _runtime.PlcLinkSwitcher != null)
            {
                _btnPlcLink = new Button
                {
                    Location = new Point(800, 12),
                    Width = 130,
                    Text = "PLC断开连接",
                };
                _btnPlcLink.Click += (s, e) => TogglePlcLink();
            }

            UpdateIntervalLabel();
            UpdatePlcLabel();
            UpdatePlcLinkButton();

            top.Controls.AddRange(new Control[]
            {
                labCap, _numCapacity, btnApply, _labInterval, _labPlc, labBeat, _heartbeat
            });
            if (_btnPlcLink != null) top.Controls.Add(_btnPlcLink);

            // 五金专属：操作员从外部停止/恢复帧触发，模拟停 PLC 触发；不影响进程暂停。
            if (_runtime != null && _runtime.TimingProvider != null)
            {
                _btnTriggerStop = new Button
                {
                    Location = new Point(940, 12),
                    Width = 130,
                    Text = "停止帧触发",
                };
                _btnTriggerStop.Click += (s, e) => ToggleOperatorTrigger();
                top.Controls.Add(_btnTriggerStop);
            }

            // 仿真存图开关：所有机型都有（存图闸门在共享保存链路），排在已有按钮之后：
            // 激光只有心跳(744)，放 800；五金依次是 PLC开关(800)/停止帧触发(940)，放 1080。
            if (_runtime != null)
            {
                int saveX = 800;
                if (_btnPlcLink != null) saveX = 940;
                if (_btnTriggerStop != null) saveX = 1080;
                _btnSimSave = new Button
                {
                    Location = new Point(saveX, 12),
                    Width = 130,
                };
                _btnSimSave.Click += (s, e) => ToggleSimSave();
                top.Controls.Add(_btnSimSave);
                UpdateSimSaveButton();
            }
            return top;
        }

        /// <summary>仿真断链/重连：心跳停止、结果发布 3 次失败后暂停，重连后恢复发送。</summary>
        private void TogglePlcLink()
        {
            if (_runtime == null) return;

            bool suspend = !_runtime.PlcLinkSuspended;
            if (!_runtime.SetPlcLinkSuspended(suspend)) return;

            UpdatePlcLinkButton();
            UpdatePlcLabel();
        }

        private void ToggleOperatorTrigger()
        {
            if (_runtime == null) return;
            _runtime.SetOperatorTriggerStopped(!_runtime.OperatorTriggerStopped);
            UpdateOperatorTriggerButton();
        }

        private void ToggleSimSave()
        {
            if (_runtime == null) return;
            _runtime.SetSaveImagesAllowed(!SimRuntimeFlags.AllowSaveInSimulation);
            UpdateSimSaveButton();
        }

        private void UpdateSimSaveButton()
        {
            if (_btnSimSave == null) return;
            _btnSimSave.Text = SimRuntimeFlags.AllowSaveInSimulation ? "仿真存图：开" : "仿真存图：关";
        }

        private void UpdateOperatorTriggerButton()
        {
            if (_btnTriggerStop == null || _runtime == null) return;
            string text = _runtime.OperatorTriggerStopped ? "继续帧触发" : "停止帧触发";
            if (_btnTriggerStop.Text != text) _btnTriggerStop.Text = text;
        }

        private void UpdatePlcLinkButton()
        {
            if (_btnPlcLink == null || _runtime == null) return;

            string text = _runtime.PlcLinkSuspended ? "重新连接" : "PLC断开连接";
            if (_btnPlcLink.Text != text) _btnPlcLink.Text = text;
        }

        private Control BuildStationGrid()
        {
            TableLayoutPanel grid = new BufferedTableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 2,
                Padding = new Padding(8, 2, 8, 2),
            };
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 58));

            for (int i = 0; i < 3; i++)
            {
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 3));

                _stageLabels[i] = CreateBody("—");
                _queueLabels[i] = CreateBody("—");

                // 标题先给兜底工位名，RefreshStations 再用状态源自报的 Name 覆盖。
                // 这里刻意不拼相机名：相机创建顺序是 下线→上线→尺寸，按索引取名字会让
                // 列标题变成"上线扫 · 下线扫"这种看起来像两个工位的错位文本。
                _titleLabels[i] = CreateTitle(_fallbackTitles[i] + " · 帧处理");
                grid.Controls.Add(WrapWithTitle(_titleLabels[i], _stageLabels[i]), i, 0);
                grid.Controls.Add(WrapWithTitle(CreateTitle("PLC 发送队列"), _queueLabels[i]), i, 1);
            }

            return grid;
        }

        /// <summary>原底部状态行。五金仿真放进右列底部，激光仿真仍贴窗体底部。</summary>
        private Panel BuildStatusBar()
        {
            Panel panel = new BufferedPanel { Dock = DockStyle.Fill, Padding = new Padding(12, 2, 8, 2) };

            if (_labCommon == null)
            {
                _labCommon = new BufferedLabel
                {
                    TextAlign = ContentAlignment.MiddleLeft,
                    ForeColor = Color.DimGray,
                    AutoEllipsis = true,
                    Text = "等待仿真运行…",
                };
            }

            _labCommon.Dock = DockStyle.Fill;
            panel.Controls.Add(_labCommon);
            return panel;
        }

        private Panel BuildBottomBar()
        {
            Panel bottom = BuildStatusBar();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 26;
            return bottom;
        }

        private Label CreateBody(string text)
        {
            bool hasTiming = _runtime != null && _runtime.TimingProvider != null;
            return new BufferedLabel
            {
                Dock = DockStyle.Fill,
                AutoSize = false,
                Font = new Font("Consolas", hasTiming ? 9F : 10F),
                Padding = new Padding(hasTiming ? 6 : 10),
                TextAlign = ContentAlignment.TopLeft,
                Text = text,
            };
        }

        private static Label CreateTitle(string title)
        {
            return new BufferedLabel
            {
                Text = title,
                Dock = DockStyle.Top,
                Height = 24,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 0, 0),
                BackColor = Color.FromArgb(240, 240, 240),
                ForeColor = Color.FromArgb(64, 64, 64),
            };
        }

        private static Control WrapWithTitle(Label lab, Control body)
        {
            Panel panel = new BufferedPanel { Dock = DockStyle.Fill, Padding = new Padding(4) };

            body.Dock = DockStyle.Fill;
            panel.Controls.Add(body);
            panel.Controls.Add(lab);
            return panel;
        }

        /// <summary>
        /// 右列文本每帧都会变；普通 Label 先擦背景再画字，在深色面板上表现为整列闪烁。
        /// 自绘控件树统一开双缓冲，配合 RefreshStations 的“文本未变不赋值”。
        /// </summary>
        private sealed class BufferedLabel : Label
        {
            public BufferedLabel()
            {
                DoubleBuffered = true;
            }
        }

        private sealed class BufferedPanel : Panel
        {
            public BufferedPanel()
            {
                DoubleBuffered = true;
            }
        }

        private sealed class BufferedTableLayoutPanel : TableLayoutPanel
        {
            public BufferedTableLayoutPanel()
            {
                DoubleBuffered = true;
            }
        }
    }
}