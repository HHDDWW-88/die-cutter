using HalconDotNet;
using NPOI.XSSF.Streaming.Values;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Frame_Core
{
    /// <summary>
    /// 界面显示类
    /// </summary>
    public class ShowHalconWindow : IDisposable
    {
        public HObject m_hImage = null;
        /// <summary>NG 缺陷图的显示用整图预览（带缺陷标注）；为 null 时显示 m_hImage。</summary>
        public HObject m_hDisplayImage;
        public string WindowName = "DefaultWindow";
        public Image3DClass Image3DClass = null;
        public long m_nProductID = 0;
        public long m_nImageFrameID = 0;
        public bool bIs3D = false;
        public bool m_bIsNG = false;//NG为true
        /// <summary>待检标志：命中待检公式/区间，需要人工复检。与 m_bIsNG 互斥，NG 优先。</summary>
        public bool m_bIsReview = false;
        public bool m_bIsDispose = false;


        public string m_strCamName = "Default";
        /// <summary>缺陷类别，NG 缺陷图标题用。</summary>
        public string m_strDefectName;
        /// <summary>缺陷图生成时间，NG 缺陷图标题用；MinValue 表示未设置。</summary>
        public DateTime m_dtDefectTime = DateTime.MinValue;
        /// <summary>
        /// 0：原图；1：产品图；2：3D图 3：NG小图
        /// </summary>
        public int m_nMode = 0;
        public List<MessageShowInfo> m_messageShowInfos { get; set; }
        public List<RegionShowInfo> m_regionShowInfos { get; set; }
        public List<LineInfo> m_lineShowInfos { get; set; }

        public ImageSavePathInfo m_imageSavePathInfo = new ImageSavePathInfo();

        public ShowHalconWindow()
        {
            m_messageShowInfos = new List<MessageShowInfo>();
            m_regionShowInfos = new List<RegionShowInfo>();
            m_lineShowInfos = new List<LineInfo>();
        }

        /// <summary>界面显示优先用整图预览；没有预览时退回 m_hImage（缺陷小图）。</summary>
        public HObject DisplayImage
        {
            get { return m_hDisplayImage ?? m_hImage; }
        }

        public ShowHalconWindow Copy()
        {
            ShowHalconWindow info = new ShowHalconWindow();
            this.m_hImage?.CopyImage(out info.m_hImage);
            this.m_hDisplayImage?.CopyImage(out info.m_hDisplayImage);
            info.m_nProductID = this.m_nProductID;
            info.m_nImageFrameID = this.m_nImageFrameID;
            info.m_strCamName = m_strCamName;
            info.m_strDefectName = m_strDefectName;
            info.m_dtDefectTime = m_dtDefectTime;
            info.m_nMode = m_nMode;
            info.bIs3D = this.bIs3D;
            info.m_bIsNG = this.m_bIsNG;
            info.m_bIsReview = this.m_bIsReview;
            info.m_bIsDispose = m_bIsDispose;
            info.Image3DClass = Image3DClass?.Copy();
            info.m_messageShowInfos = new List<MessageShowInfo>(m_messageShowInfos);
            info.m_lineShowInfos = new List<LineInfo>(m_lineShowInfos);
            info.m_regionShowInfos = new List<RegionShowInfo>();
            info.m_imageSavePathInfo = m_imageSavePathInfo;
            foreach (var item in m_regionShowInfos)
            {
                RegionShowInfo regionShowInfo = new RegionShowInfo();
                item.m_hRegion?.CopyImage(out regionShowInfo.m_hRegion);
                regionShowInfo.m_stuGetColor = item.m_stuGetColor;
            }
            return info;

        }

        public void Dispose()
        {
            // 与 Copy() 的假克隆配套：CopyImage 增加引用计数，这里必须用 DisposeEx 递减；
            // 直接 Dispose 会绕过计数，提前释放共享图像。
            HObject image = m_hImage;
            m_hImage = null;
            image?.DisposeEx();

            HObject displayImage = m_hDisplayImage;
            m_hDisplayImage = null;
            displayImage?.DisposeEx();

            Image3DClass?.Dispose();
            Image3DClass = null;

            if (m_regionShowInfos != null)
            {
                for (int i = 0; i < m_regionShowInfos.Count; i++)
                {
                    HObject region = m_regionShowInfos[i]?.m_hRegion;
                    if (m_regionShowInfos[i] != null) m_regionShowInfos[i].m_hRegion = null;
                    region?.DisposeEx();
                }
                m_regionShowInfos.Clear();
            }

            m_messageShowInfos?.Clear();
            m_lineShowInfos?.Clear();
        }
    }



}
