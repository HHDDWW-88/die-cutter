using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;

namespace Frame_Core
{
    /// <summary>
    /// ImageSave.xaml 的交互逻辑
    /// </summary>
    public partial class WindowImageSave : Window
    {
        VM_ImageSave VM = new VM_ImageSave();
        public WindowImageSave(NewImageSaveParamer newImageSaveParamer)
        {
            InitializeComponent();
            // WPF 统一样式接线点：注入令牌资源字典，XAML 里的 DynamicResource 随即生效。
            WpfStylingHook.Style(this);
            this.DataContext = VM;
            VM.Init(newImageSaveParamer);
            Init_ItemsControl();
        }
        public void Init_ItemsControl()
        {

            LeftItemsControl.ItemsSource = Service_Camera.GetCam_Names().ToList();

            if (LeftItemsControl.Items.Count > 0)
            {
                LeftItemsControl.SelectedIndex = 0;
            }
        }

        private void LeftItemsControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            int index = LeftItemsControl.SelectedIndex;

            if (index < 0)
            {
                return;
            }

            if (VM.Paramer.ImageSaveConfigItems == null)
            {
                return;
            }

            if (index >= VM.Paramer.ImageSaveConfigItems.Count)
            {
                return;
            }

            Update_View();

            ImageSaveParamConfig config = VM.Paramer.ImageSaveConfigItems[index];

            RightConfigGrid.DataContext = config;
            UpdateSamplingStats();
        }

        /// <summary>显示当前相机本小时的抽样计数，便于现场判断“为什么没图”。</summary>
        private void UpdateSamplingStats()
        {
            try
            {
                int index = LeftItemsControl.SelectedIndex;
                if (index < 0 || Project.Instance == null || Project.Instance.ImageSampler == null)
                {
                    SamplingStatsText.Text = "本小时抽样：-";
                    return;
                }

                ImageSamplingStats stats = Project.Instance.ImageSampler.GetStats(index);
                SamplingStatsText.Text = $"本小时抽样：尝试 {stats.Attempted}，保存 {stats.Saved}，抑制 {stats.Suppressed}";
            }
            catch
            {
                SamplingStatsText.Text = "本小时抽样：-";
            }
        }

        /// <summary>把当前相机的抽样配置复制到所有相机，避免逐台重复设置。</summary>
        private void ApplySamplingToAll_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                int index = LeftItemsControl.SelectedIndex;
                if (index < 0 || VM.Paramer.ImageSaveConfigItems == null) return;
                if (index >= VM.Paramer.ImageSaveConfigItems.Count) return;

                ImageSamplingConfig source = VM.Paramer.ImageSaveConfigItems[index].SamplingParamer;
                if (source == null) return;

                foreach (ImageSaveParamConfig config in VM.Paramer.ImageSaveConfigItems)
                {
                    config.SamplingParamer = source.Clone();
                }

                VM.Paramer.Save();
                UpdateSamplingStats();
                MessageBox.Show("抽样配置已应用到全部相机。", "保存设置",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("应用到全部失败：" + ex.Message, "保存设置",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Update_View()
        {
            int index = LeftItemsControl.SelectedIndex;

            if (index < 0)
            {
                return;
            }

            SourceImageRow.Visibility = Visibility.Visible;
            ScreenshotRow.Visibility = Visibility.Visible;
            ProductImageRow.Visibility = Visibility.Visible;
            ProductScreenshotRow.Visibility = Visibility.Visible;
            BigImageRow.Visibility = Visibility.Visible;
            BigScreenshotRow.Visibility = Visibility.Visible;
            // 缺陷小图选项仅外观线扫（index 0/1）可见；尺寸/其他工位不产生裁剪小图，整行隐藏。
            NGSmallImageRow.Visibility = index >= 2 ? Visibility.Collapsed : Visibility.Visible;
            Image3DRow.Visibility = Visibility.Visible;
            if (index == 0)
            {
                ScreenshotRow.Visibility = Visibility.Collapsed;
                BigScreenshotRow.Visibility = Visibility.Collapsed;
                Image3DRow.Visibility = Visibility.Collapsed;
            }
            else if (index == 1)
            {
                ScreenshotRow.Visibility = Visibility.Collapsed;
                BigScreenshotRow.Visibility = Visibility.Collapsed;
                Image3DRow.Visibility = Visibility.Collapsed;
            }
            else if (index == 2)
            {
                ProductImageRow.Visibility = Visibility.Collapsed;
                ProductScreenshotRow.Visibility = Visibility.Collapsed;
                BigImageRow.Visibility = Visibility.Collapsed;
                BigScreenshotRow.Visibility = Visibility.Collapsed;
                Image3DRow.Visibility = Visibility.Collapsed;
            }
            else if (index == 3)
            {
                ProductImageRow.Visibility = Visibility.Collapsed;
                ProductScreenshotRow.Visibility = Visibility.Collapsed;
                BigImageRow.Visibility = Visibility.Collapsed;
                BigScreenshotRow.Visibility = Visibility.Collapsed;          
                Image3DRow.Visibility = Visibility.Collapsed;
            }
            else if (index == 4)
            {
                ProductImageRow.Visibility = Visibility.Collapsed;
                ProductScreenshotRow.Visibility = Visibility.Collapsed;
                BigImageRow.Visibility = Visibility.Collapsed;
                BigScreenshotRow.Visibility = Visibility.Collapsed;
                Image3DRow.Visibility = Visibility.Collapsed;
            }
            else if (index == 5)
            {
                ProductImageRow.Visibility = Visibility.Collapsed;
                ProductScreenshotRow.Visibility = Visibility.Collapsed;
                BigImageRow.Visibility = Visibility.Collapsed;
                BigScreenshotRow.Visibility = Visibility.Collapsed;
                Image3DRow.Visibility = Visibility.Collapsed;
            }
           
        }

        private void Window_Closed(object sender, EventArgs e)
        {
            BindingOperations.ClearAllBindings(this);  // 清除所有子元素的绑定
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
    }
}
