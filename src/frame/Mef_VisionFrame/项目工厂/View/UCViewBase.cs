using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Mef_VisionFrame
{
    public partial class UCViewBase : UserControl
    {
        public UCViewBase()
        {
            InitializeComponent();

            // 主题在构造期就下发：视图是“先建好、后挂到主窗体”，
            // 等到 OnLoad 再上色的话，首帧会先按 Designer 原始配色画一遍、
            // 再被整体刷成主题色——主界面刚出现时那一闪就是这个。
            // Apply 幂等，OnLoad 里再下一次只是兜底。
            Frame_UI.WinForms.WinFormsThemeApplier.Apply(this);

            // 视图里图层多（相机格子、统计表），双缓冲让首帧和后续重排都不露白。
            DoubleBuffered = true;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            // 主视图 UC 链在运行期才被创建并挂进主窗体，错过了窗体构造期的统一样式下发，
            // 这里在 Load 时对本 UC 整棵树补一次。方法幂等，重复调用无副作用。
            Frame_UI.WinForms.WinFormsThemeApplier.Apply(this);
        }

        /// <summary>让页签头按数量等宽铺满整个控件宽度。</summary>
        protected static void FillTabsWidth(AntdUI.Tabs tabs)
        {
            if (tabs == null) return;
            // 页签标题加大一号并加粗
            Font baseFont = tabs.Font;
            tabs.Font = new Font(baseFont.FontFamily, baseFont.Size + 1F,
                baseFont.Style | FontStyle.Bold, baseFont.Unit);
            tabs.Gap = 0;
            // 固定少量页签不需要溢出滚动菜单；也避开 AntdUI 1.6.13 Gap=0 时
            // 溢出按钮生成 0 宽 Bitmap 抛异常的问题
            tabs.TypExceed = AntdUI.TabTypExceed.None;

            Action update = () =>
            {
                int count = tabs.Pages.Count;
                // AntdUI 布局使用 ClientRectangle 扣除 Margin 后的区域
                int width = tabs.ClientSize.Width - tabs.Margin.Horizontal;
                if (count <= 0 || width <= 0) return;

                int perTab = width / count;
                // ItemSize 是逻辑像素，AntdUI 内部会乘 DPI 再向上取整
                float dpi = AntdUI.Config.Dpi;
                if (dpi <= 0) dpi = 1F;
                int item = (int)Math.Floor(perTab / dpi);

                if (item <= 0) tabs.ItemSize = null;
                else tabs.ItemSize = item;
            };

            tabs.Resize += delegate { update(); };
            tabs.HandleCreated += delegate { update(); };
            update();
        }

        public virtual void RefreshView()
        {

        }

        public virtual void InitView()
        {

        }

        /// <summary>工艺配方已发布：重建配方派生显示，但保留当前卷累计数据。默认无操作。</summary>
        public virtual void OnRecipeChanged()
        {

        }
    }
}
