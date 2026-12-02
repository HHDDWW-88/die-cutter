using Frame_Core;
using Frame_UI.Wpf;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ShapeLine = System.Windows.Shapes.Line;

namespace Mef_VisionFrame.调试设置.WPF
{
    /// <summary>
    /// 调试界面的卡片构建器。
    ///
    /// 本类只描述结构与层级，颜色一律以资源引用绑定令牌键，
    /// 不允许出现 Color.FromRgb —— 否则“调试壳统一皮肤”会在卡片这一层漏掉。
    /// </summary>
    internal sealed class DebugProcessCardFactory
    {
        private readonly ModuleRunStateReader stateReader;

        public DebugProcessCardFactory(ModuleRunStateReader stateReader)
        {
            this.stateReader = stateReader;
        }

        public Button CreateProcessCard(Frame_Core.Process proc, bool selected)
        {
            StackPanel stack = new StackPanel();
            StackPanel header = new StackPanel { Orientation = Orientation.Horizontal };
            header.Children.Add(CreateBadge("相机", selected ? "State.Ok" : "State.Idle"));
            header.Children.Add(CreateText(proc.processInfo.ProcessName, 15, "Text.Primary"));
            stack.Children.Add(header);
            stack.Children.Add(CreateText(
                "流程 " + proc.processInfo.ProcessID + " / 模块 " + proc.m_ModuleObjList.Count,
                12,
                "Accent.Muted"));

            return CreateCardButton(
                stack,
                selected ? "Accent.Primary" : "Line.Normal",
                selected ? "Selection.Background" : "Surface.PanelDeep");
        }

        public Button CreatePluginTile(string name, string category, bool selected)
        {
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border icon = CreateModuleIcon(category, false);
            Grid.SetColumn(icon, 0);
            grid.Children.Add(icon);

            StackPanel text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(CreateText(name, 13, "Text.Primary"));
            text.Children.Add(CreateText(
                string.IsNullOrWhiteSpace(category) ? "未分类" : category,
                11,
                "Accent.Muted"));
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            return CreateCardButton(
                grid,
                selected ? "Accent.Secondary" : "Line.Normal",
                selected ? "Selection.Background" : "Surface.PanelDeep");
        }

        public Button CreateSelectedModuleCard(IPlugin module, bool selected, bool disabledByCraft)
        {
            string pluginName = module.moduleInfo.PluginName;
            PluginsInfo info;
            string category = PluginService.pluginsDictionary.TryGetValue(pluginName, out info)
                ? info.PluginsCategory
                : null;

            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(122) });

            Border icon = CreateModuleIcon(category, true);
            Grid.SetColumn(icon, 0);
            grid.Children.Add(icon);

            // 配方关闭的模块只弱化，不设 IsEnabled=false：双击仍要能进插件窗口
            string nameKey = disabledByCraft ? "Text.Hint" : "Text.Primary";
            string infoKey = disabledByCraft ? "Text.Hint" : "Accent.Muted";
            string stateKey = disabledByCraft ? "State.Idle" : "Text.Secondary";

            StackPanel stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(CreateText(module.moduleInfo.ModuleName, 15, nameKey));
            stack.Children.Add(CreateText("插件：" + pluginName, 12, infoKey));
            stack.Children.Add(CreateText(
                "编号：" + module.moduleInfo.ModuleEncode
                    + (disabledByCraft ? " / 未启用（配方关闭）" : " / 启用：" + module.moduleInfo.IsUse),
                12,
                stateKey));
            Grid.SetColumn(stack, 1);
            grid.Children.Add(stack);

            StackPanel runPanel = CreateRunStatusPanel(module);
            Grid.SetColumn(runPanel, 2);
            grid.Children.Add(runPanel);

            return CreateCardButton(
                grid,
                selected ? "Accent.Secondary"
                    : disabledByCraft ? "Line.Subtle" : "Line.Normal",
                selected ? "Selection.Background" : "Surface.PanelDeep");
        }

        public TextBlock CreateText(string text, double size, string foregroundKey)
        {
            TextBlock block = new TextBlock
            {
                Text = text,
                FontSize = size,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 1, 0, 1)
            };
            block.SetResourceReference(TextBlock.ForegroundProperty, foregroundKey);
            return block;
        }

        private Button CreateCardButton(object content, string borderKey, string backgroundKey)
        {
            Button button = new Button
            {
                Content = content,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 10),
                Padding = new Thickness(12),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            button.SetResourceReference(Control.BorderBrushProperty, borderKey);
            button.SetResourceReference(Control.BackgroundProperty, backgroundKey);
            button.SetResourceReference(Control.ForegroundProperty, "Text.Primary");
            return button;
        }

        private Border CreateModuleIcon(string category, bool moduleInstance)
        {
            string colorKey = ThemeScope.CategoryResourceKey(category);
            Grid iconGrid = new Grid { Width = 30, Height = 30 };

            Ellipse ring = new Ellipse
            {
                StrokeThickness = 1.6,
                Width = 30,
                Height = 30
            };
            ring.SetResourceReference(Shape.StrokeProperty, colorKey);
            ring.SetResourceReference(Shape.FillProperty, "Surface.PanelDeep");
            iconGrid.Children.Add(ring);

            FrameworkElement shape = CreateCategoryShape(category, moduleInstance, colorKey);
            shape.HorizontalAlignment = HorizontalAlignment.Center;
            shape.VerticalAlignment = VerticalAlignment.Center;
            iconGrid.Children.Add(shape);

            Border icon = new Border
            {
                Width = 38,
                Height = 38,
                Margin = new Thickness(0, 0, 8, 0),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Child = iconGrid
            };
            icon.SetResourceReference(Border.BorderBrushProperty, colorKey);
            icon.SetResourceReference(Border.BackgroundProperty, "Surface.Canvas");
            return icon;
        }

        private FrameworkElement CreateCategoryShape(string category, bool moduleInstance, string colorKey)
        {
            string c = category ?? string.Empty;
            if (c.Contains("定位") || c.Contains("找") || c.Contains("匹配"))
            {
                Grid target = new Grid { Width = 18, Height = 18 };
                Ellipse outer = new Ellipse { StrokeThickness = 1.8, Width = 18, Height = 18 };
                outer.SetResourceReference(Shape.StrokeProperty, colorKey);
                target.Children.Add(outer);

                Ellipse inner = new Ellipse
                {
                    StrokeThickness = 1.4,
                    Width = 8,
                    Height = 8,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                inner.SetResourceReference(Shape.StrokeProperty, colorKey);
                target.Children.Add(inner);

                target.Children.Add(CreateLine(9, 0, 9, 18, colorKey, 1));
                target.Children.Add(CreateLine(0, 9, 18, 9, colorKey, 1));
                return target;
            }

            if (c.Contains("测量") || c.Contains("尺寸") || c.Contains("角度"))
            {
                Grid ruler = new Grid { Width = 20, Height = 16 };
                ruler.Children.Add(CreateLine(2, 12, 18, 4, colorKey, 2));
                ruler.Children.Add(CreateLine(5, 10, 5, 15, colorKey, 1.2));
                ruler.Children.Add(CreateLine(10, 8, 10, 13, colorKey, 1.2));
                ruler.Children.Add(CreateLine(15, 5, 15, 10, colorKey, 1.2));
                return ruler;
            }

            if (c.Contains("检测") || c.Contains("缺陷") || c.Contains("Blob"))
            {
                Grid lens = new Grid { Width = 20, Height = 20 };
                Ellipse glass = new Ellipse
                {
                    StrokeThickness = 1.8,
                    Width = 15,
                    Height = 15,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top
                };
                glass.SetResourceReference(Shape.StrokeProperty, colorKey);
                lens.Children.Add(glass);
                lens.Children.Add(CreateLine(13, 13, 19, 19, colorKey, 2));

                Ellipse dot = new Ellipse
                {
                    Width = 4,
                    Height = 4,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                dot.SetResourceReference(Shape.FillProperty, colorKey);
                lens.Children.Add(dot);
                return lens;
            }

            if (c.Contains("标定"))
            {
                Grid check = new Grid { Width = 18, Height = 18 };
                for (int r = 0; r < 3; r++)
                {
                    for (int col = 0; col < 3; col++)
                    {
                        Rectangle cell = new Rectangle
                        {
                            Width = 4,
                            Height = 4,
                            StrokeThickness = 0.8,
                            Margin = new Thickness(col * 6, r * 6, 0, 0),
                            HorizontalAlignment = HorizontalAlignment.Left,
                            VerticalAlignment = VerticalAlignment.Top
                        };
                        cell.SetResourceReference(Shape.StrokeProperty, colorKey);
                        if ((r + col) % 2 == 0)
                        {
                            cell.SetResourceReference(Shape.FillProperty, colorKey);
                        }
                        else
                        {
                            cell.Fill = Brushes.Transparent;
                        }
                        check.Children.Add(cell);
                    }
                }
                return check;
            }

            Grid blocks = new Grid { Width = 18, Height = 18 };
            blocks.Children.Add(CreateBlock(HorizontalAlignment.Left, VerticalAlignment.Top, colorKey, true, false));
            blocks.Children.Add(CreateBlock(HorizontalAlignment.Right, VerticalAlignment.Top, colorKey, true, false));
            blocks.Children.Add(CreateBlock(HorizontalAlignment.Left, VerticalAlignment.Bottom, colorKey, true, false));
            blocks.Children.Add(CreateBlock(HorizontalAlignment.Right, VerticalAlignment.Bottom, colorKey, moduleInstance, true));
            return blocks;
        }

        private static ShapeLine CreateLine(double x1, double y1, double x2, double y2, string colorKey, double thickness)
        {
            ShapeLine line = new ShapeLine
            {
                X1 = x1,
                Y1 = y1,
                X2 = x2,
                Y2 = y2,
                StrokeThickness = thickness
            };
            line.SetResourceReference(Shape.StrokeProperty, colorKey);
            return line;
        }

        private static Rectangle CreateBlock(
            HorizontalAlignment horizontal,
            VerticalAlignment vertical,
            string colorKey,
            bool filled,
            bool outlined)
        {
            Rectangle block = new Rectangle
            {
                Width = 7,
                Height = 7,
                RadiusX = 1,
                RadiusY = 1,
                HorizontalAlignment = horizontal,
                VerticalAlignment = vertical
            };
            if (filled)
            {
                block.SetResourceReference(Shape.FillProperty, colorKey);
            }
            else
            {
                block.Fill = Brushes.Transparent;
            }
            if (outlined)
            {
                block.SetResourceReference(Shape.StrokeProperty, colorKey);
                block.StrokeThickness = 1;
            }
            return block;
        }

        private StackPanel CreateRunStatusPanel(IPlugin module)
        {
            StackPanel panel = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };

            panel.Children.Add(CreateRunStatusBadge(module));

            TextBlock elapsed = new TextBlock
            {
                Text = "耗时：" + stateReader.GetElapsedText(module),
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 4, 0, 0)
            };
            elapsed.SetResourceReference(TextBlock.ForegroundProperty, "Text.Secondary");
            panel.Children.Add(elapsed);

            return panel;
        }

        private Border CreateRunStatusBadge(IPlugin module)
        {
            ModuleRunState state = stateReader.GetState(module);
            string text = state == ModuleRunState.Success ? "成功" : (state == ModuleRunState.Failed ? "失败" : "未执行");
            string accentKey = state == ModuleRunState.Success
                ? "State.Ok"
                : state == ModuleRunState.Failed
                    ? "State.Fail"
                    : "State.Idle";

            Grid content = new Grid { Height = 22 };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Ellipse dot = new Ellipse
            {
                Width = 8,
                Height = 8,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            dot.SetResourceReference(Shape.FillProperty, accentKey);
            content.Children.Add(dot);

            TextBlock label = new TextBlock
            {
                Text = text,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 0, 0)
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Text.Primary");
            Grid.SetColumn(label, 1);
            content.Children.Add(label);

            Border badge = new Border
            {
                MinWidth = 70,
                Height = 26,
                Padding = new Thickness(8, 1, 8, 1),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(13),
                BorderThickness = new Thickness(1),
                Child = content,
                ToolTip = stateReader.GetToolTip(module, state)
            };
            badge.SetResourceReference(Border.BorderBrushProperty, accentKey);
            badge.SetResourceReference(Border.BackgroundProperty, "Surface.Canvas");
            return badge;
        }

        private Border CreateBadge(string text, string colorKey)
        {
            TextBlock label = new TextBlock
            {
                Text = text,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, colorKey);

            Border badge = new Border
            {
                Height = 22,
                MinWidth = 38,
                Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(6, 1, 6, 1),
                BorderThickness = new Thickness(1),
                Child = label
            };
            badge.SetResourceReference(Border.BorderBrushProperty, colorKey);
            badge.SetResourceReference(Border.BackgroundProperty, "Surface.Canvas");
            return badge;
        }
    }
}
