using NPOI.SS.Formula.Functions;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using static System.Windows.Forms.VisualStyles.VisualStyleElement.Window;
using Frame_Core;

namespace Mef_VisionFrame
{
    public partial class Form_DefectRules : Form
    {
        enum ModelEnum { 编辑, 添加 }

        ModelEnum currentModel = ModelEnum.编辑;
        List<DefectCraft_DieCuttingCut> defectCrafts = null;
        DefectCraft_DieCuttingCut currentDefectCraft = null;

        /// <summary>待检模式：隐藏条件1，只编辑有无检测与条件2~4。</summary>
        private readonly bool reviewMode;

        /// <summary>添加模式：本工位已知类名候选；空表示不提供候选。</summary>
        private readonly IReadOnlyList<string> knownNames = new List<string>();
        /// <summary>添加模式：当前工位已有名称，用于查重。</summary>
        private readonly List<string> existingNames = new List<string>();
        /// <summary>knownNames 是否来自配方绑定且可读的分类规则；false 时不做未知类名硬警告。</summary>
        private readonly bool knownNamesAuthoritative;
        /// <summary>填充候选时抑制 SelectedIndexChanged，避免自动把第一项填进名称框。</summary>
        private bool suppressCandidateEvent;

        public Form_DefectRules(List<DefectCraft_DieCuttingCut> _defectCrafts, int index, bool reviewMode = false)
        {
            InitializeComponent();
            this.reviewMode = reviewMode;
            // 编辑模式保持“应用后不关窗”的连续编辑流程，按钮文案必须与行为一致。
            btnOk.Text = "应用";
            btnCancel.Text = "关闭";
            CreateEditHintLabel();
            Frame_Core.FormStylingHook.Style(this);
            Init();
            ApplyReviewMode();
            defectCrafts = _defectCrafts;
            currentModel = ModelEnum.编辑;
            input_detectionItem.Enabled = false;
            if (defectCrafts != null)
            {
                // 提取所有名称，过滤空值
                string[] names = defectCrafts.Select(x => x.Name).ToArray();
                select_detectionItem.Items.Clear();
                select_detectionItem.Items.AddRange(names);

                if (index >= 0 && _defectCrafts.Count > index) select_detectionItem.SelectedIndex = index;
            }
        }


        public Form_DefectRules(DefectCraft_DieCuttingCut _currentDefectCraft, bool reviewMode = false,
            IReadOnlyList<string> knownNames = null, IEnumerable<string> existingNames = null,
            bool knownNamesAuthoritative = false, string stationHint = null)
        {
            InitializeComponent();
            this.reviewMode = reviewMode;
            this.knownNames = knownNames ?? new List<string>();
            this.existingNames = (existingNames ?? Enumerable.Empty<string>())
                .Select(DieCutDefectCatalog.NormalizeName)
                .Where(p => p.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            this.knownNamesAuthoritative = knownNamesAuthoritative;
            if (!reviewMode) CreateStationHintLabel(stationHint);
            Frame_Core.FormStylingHook.Style(this);
            Init();
            ApplyReviewMode();
            currentDefectCraft = _currentDefectCraft;
            currentModel = ModelEnum.添加;
            SetupKnownNameCandidates();

            ParamToView(currentDefectCraft);
        }

        /// <summary>编辑模式底部提示：说明“应用”与“关闭”的区别，避免误以为按钮失效。</summary>
        private void CreateEditHintLabel()
        {
            AntdUI.Label hint = new AntdUI.Label
            {
                Location = new Point(45, 563),
                Size = new Size(840, 20),
                Text = "下拉可切换检测项；“应用”保存当前项，“关闭”退出编辑",
                ForeColor = Color.FromArgb(120, 120, 120),
            };
            Controls.Add(hint);
        }

        /// <summary>添加模式顶部提示：说明名称来源与后续还需设置的列。</summary>
        private void CreateStationHintLabel(string stationHint)
        {
            AntdUI.Label hint = new AntdUI.Label
            {
                Location = new Point(45, 62),
                Size = new Size(953, 16),
                Text = string.IsNullOrWhiteSpace(stationHint)
                    ? "名称必须与流程/插件输出的 ClassName 完全一致；新增后还需在表格设置剔片/重度/阈值"
                    : stationHint,
                ForeColor = Color.FromArgb(120, 120, 120),
            };
            Controls.Add(hint);
        }

        /// <summary>添加模式：把本工位已知类名放进下拉，排除已存在的名称；无候选时隐藏下拉。</summary>
        private void SetupKnownNameCandidates()
        {
            select_detectionItem.Items.Clear();
            HashSet<string> existing = new HashSet<string>(existingNames, StringComparer.Ordinal);
            List<string> candidates = new List<string>();
            foreach (string raw in knownNames)
            {
                string name = DieCutDefectCatalog.NormalizeName(raw);
                if (name.Length == 0 || existing.Contains(name)) continue;
                if (candidates.Any(p => string.Equals(p, name, StringComparison.Ordinal))) continue;
                candidates.Add(name);
            }

            if (candidates.Count == 0)
            {
                select_detectionItem.Visible = false;
                select_detectionItem.Enabled = false;
                return;
            }

            suppressCandidateEvent = true;
            try
            {
                select_detectionItem.Items.AddRange(candidates.ToArray());
                try
                {
                    select_detectionItem.SelectedIndex = -1;
                }
                catch
                {
                    select_detectionItem.Text = string.Empty;
                }
                select_detectionItem.PlaceholderText = "选择已知类名（可选）";
            }
            finally
            {
                suppressCandidateEvent = false;
            }
            select_detectionItem.Enabled = true;
        }

        private void Form_DefectRules_Load(object sender, EventArgs e)
        {
            btnOk.DialogResult = DialogResult.OK;
            btnCancel.DialogResult = DialogResult.Cancel;
            this.AcceptButton = btnOk;
            this.CancelButton = btnCancel;
        }
        private void Form_DefectRules_FormClosing(object sender, FormClosingEventArgs e)
        {

            // 点击确定按钮且校验不通过，取消关闭
            if (this.DialogResult == DialogResult.OK)
            {
                if (currentModel == ModelEnum.添加)
                {
                    string name = DieCutDefectCatalog.NormalizeName(input_detectionItem.Text);
                    if (name.Length == 0)
                    {
                        MessageBox.Show("检测项名称不能为空");
                        e.Cancel = true;
                        this.DialogResult = DialogResult.None;
                        return;
                    }

                    if (DieCutDefectCatalog.IsDuplicateName(name, existingNames))
                    {
                        MessageBox.Show("检测项名称已存在，不能重复添加");
                        e.Cancel = true;
                        this.DialogResult = DialogResult.None;
                        return;
                    }

                    if (knownNamesAuthoritative && knownNames.Count > 0 &&
                        !knownNames.Any(p => string.Equals(DieCutDefectCatalog.NormalizeName(p), name, StringComparison.Ordinal)))
                    {
                        DialogResult result = MessageBox.Show(
                            $"“{name}”不在本工位已知输出类名中，运行期可能永远不会命中。\r\n仍要添加吗？",
                            "未知类名", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                        if (result != DialogResult.Yes)
                        {
                            e.Cancel = true;
                            this.DialogResult = DialogResult.None;
                            return;
                        }
                    }
                }
                else if (currentModel == ModelEnum.编辑)
                {
                    e.Cancel = true;
                    // 重置窗体结果，避免残留OK状态
                    this.DialogResult = DialogResult.None;
                }
            }
        }
        /// <summary>待检模式：待检判定不使用条件1（膜区数量），隐藏并清零。</summary>
        private void ApplyReviewMode()
        {
            if (!reviewMode) return;

            label3.Visible = false;
            label4.Visible = false;
            Condition1_En.Visible = false;
            Condition1_MembraneNum.Visible = false;
            Condition1AndCondition2_Logic.Visible = false;
            Condition1_En.Checked = false;
        }

        private void Init()
        {
            Condition1AndCondition2_Logic.Items.Clear();
            string[] AndOrLogic = Enum.GetNames(typeof(AndOrLogicEnum));
            string[] DefectDataSource = Enum.GetNames(typeof(DefectDataSourceEnum));
            Condition1AndCondition2_Logic.Items.AddRange(AndOrLogic);
            Condition2AndCondition3_Logic.Items.AddRange(AndOrLogic);
            Condition3AndCondition4_Logic.Items.AddRange(AndOrLogic);
            Condition2_Logic1.Items.AddRange(AndOrLogic);
            Condition2_Logic2.Items.AddRange(AndOrLogic);
            Condition3_Logic1.Items.AddRange(AndOrLogic);
            Condition4_Logic1.Items.AddRange(AndOrLogic);

            Condition2_DataSource1.Items.AddRange(DefectDataSource);
            Condition2_DataSource2.Items.AddRange(DefectDataSource);
            Condition2_DataSource3.Items.AddRange(DefectDataSource);
            Condition3_DataSource1.Items.AddRange(DefectDataSource);
            Condition3_DataSource2.Items.AddRange(DefectDataSource);
            Condition4_DataSource1.Items.AddRange(DefectDataSource);
            Condition4_DataSource2.Items.AddRange(DefectDataSource);
        }


        private void ParamToView(DefectCraft_DieCuttingCut defectCraft)
        {
            if (defectCraft == null) return;
            input_detectionItem.Text = defectCraft.Name;
            Condition1_En.Checked = reviewMode ? false : defectCraft.Condition1_En;
            Condition1_MembraneNum.Value = reviewMode ? 0 : defectCraft.Condition1_MembraneNum;

            Condition1AndCondition2_Logic.SelectedIndex = (int)defectCraft.Condition1AndCondition2_Logic;
            Condition2_En.Checked = defectCraft.Condition2_En;
            Condition2_DataSource1.SelectedIndex = (int)defectCraft.Condition2_DataSource1;
            Condition2_Data1.Value = (decimal)defectCraft.Condition2_Data1;
            Condition2_Logic1.SelectedIndex = (int)defectCraft.Condition2_Logic1;
            Condition2_DataSource2.SelectedIndex = (int)defectCraft.Condition2_DataSource2;
            Condition2_Data2.Value = (decimal)defectCraft.Condition2_Data2;
            Condition2_Logic2.SelectedIndex = (int)defectCraft.Condition2_Logic2;
            Condition2_DataSource3.SelectedIndex = (int)defectCraft.Condition2_DataSource3;
            Condition2_Data3.Value = (decimal)defectCraft.Condition2_Data3;

            Condition2AndCondition3_Logic.SelectedIndex = (int)defectCraft.Condition2AndCondition3_Logic;
            Condition3_En.Checked = defectCraft.Condition3_En;
            Condition3_DataSource1.SelectedIndex = (int)defectCraft.Condition3_DataSource1;
            Condition3_Data1.Value = (decimal)defectCraft.Condition3_Data1;
            Condition3_Logic1.SelectedIndex = (int)defectCraft.Condition3_Logic1;
            Condition3_DataSource2.SelectedIndex = (int)defectCraft.Condition3_DataSource2;
            Condition3_Data2.Value = (decimal)defectCraft.Condition3_Data2;

            Condition3AndCondition4_Logic.SelectedIndex = (int)defectCraft.Condition3AndCondition4_Logic;
            Condition4_En.Checked = defectCraft.Condition4_En;
            Condition4_DataSource1.SelectedIndex = (int)defectCraft.Condition4_DataSource1;
            Condition4_Data1.Value = (decimal)defectCraft.Condition4_Data1;
            Condition4_Logic1.SelectedIndex = (int)defectCraft.Condition4_Logic1;
            Condition4_DataSource2.SelectedIndex = (int)defectCraft.Condition4_DataSource2;
            Condition4_Data2.Value = (decimal)defectCraft.Condition4_Data2;

            cbx_HaveOrNot.Checked = defectCraft.HaveOrNot;
        }

        private void ViewToParam(DefectCraft_DieCuttingCut defectCraft)
        {
            if (defectCraft == null) return;
            defectCraft.Name = DieCutDefectCatalog.NormalizeName(input_detectionItem.Text);
            defectCraft.Condition1_En = Condition1_En.Checked;
            defectCraft.Condition1_MembraneNum = (int)Condition1_MembraneNum.Value;

            defectCraft.Condition1AndCondition2_Logic = (AndOrLogicEnum)Condition1AndCondition2_Logic.SelectedIndex;
            defectCraft.Condition2_En = Condition2_En.Checked;
            defectCraft.Condition2_DataSource1 = (DefectDataSourceEnum)Condition2_DataSource1.SelectedIndex;
            defectCraft.Condition2_Data1 = (double)Condition2_Data1.Value;
            defectCraft.Condition2_Logic1 = (AndOrLogicEnum)Condition2_Logic1.SelectedIndex;
            defectCraft.Condition2_DataSource2 = (DefectDataSourceEnum)Condition2_DataSource2.SelectedIndex;
            defectCraft.Condition2_Data2 = (double)Condition2_Data2.Value;
            defectCraft.Condition2_Logic2 = (AndOrLogicEnum)Condition2_Logic2.SelectedIndex;
            defectCraft.Condition2_DataSource3 = (DefectDataSourceEnum)Condition2_DataSource3.SelectedIndex;
            defectCraft.Condition2_Data3 = (double)Condition2_Data3.Value;

            defectCraft.Condition2AndCondition3_Logic = (AndOrLogicEnum)Condition2AndCondition3_Logic.SelectedIndex;
            defectCraft.Condition3_En = Condition3_En.Checked;
            defectCraft.Condition3_DataSource1 = (DefectDataSourceEnum)Condition3_DataSource1.SelectedIndex;
            defectCraft.Condition3_Data1 = (double)Condition3_Data1.Value;
            defectCraft.Condition3_Logic1 = (AndOrLogicEnum)Condition3_Logic1.SelectedIndex;
            defectCraft.Condition3_DataSource2 = (DefectDataSourceEnum)Condition3_DataSource2.SelectedIndex;
            defectCraft.Condition3_Data2 = (double)Condition3_Data2.Value;

            defectCraft.Condition3AndCondition4_Logic = (AndOrLogicEnum)Condition3AndCondition4_Logic.SelectedIndex;
            defectCraft.Condition4_En = Condition4_En.Checked;
            defectCraft.Condition4_DataSource1 = (DefectDataSourceEnum)Condition4_DataSource1.SelectedIndex;
            defectCraft.Condition4_Data1 = (double)Condition4_Data1.Value;
            defectCraft.Condition4_Logic1 = (AndOrLogicEnum)Condition4_Logic1.SelectedIndex;
            defectCraft.Condition4_DataSource2 = (DefectDataSourceEnum)Condition4_DataSource2.SelectedIndex;
            defectCraft.Condition4_Data2 = (double)Condition4_Data2.Value;

            defectCraft.HaveOrNot = cbx_HaveOrNot.Checked;
        }

        private void btnOk_Click(object sender, EventArgs e)
        {
            ViewToParam(currentDefectCraft);
        }


        private void detectionItem_SelectedIndexChanged(object sender, AntdUI.IntEventArgs e)
        {
            if (suppressCandidateEvent) return;

            if (currentModel == ModelEnum.添加)
            {
                string selected = Convert.ToString(select_detectionItem.SelectedValue);
                if (string.IsNullOrWhiteSpace(selected)) selected = select_detectionItem.Text;
                if (!string.IsNullOrWhiteSpace(selected))
                    input_detectionItem.Text = DieCutDefectCatalog.NormalizeName(selected);
                return;
            }

            if (defectCrafts == null) return;
            int index = select_detectionItem.SelectedIndex;
            currentDefectCraft = defectCrafts[index];
            ParamToView(currentDefectCraft);
        }

        private void timer1_Tick(object sender, EventArgs e)
        {
            try
            {
                if (currentDefectCraft != null)
                {
                    input_ConditionalFormat.Text = reviewMode
                        ? currentDefectCraft.GetReviewConditionalFormat()
                        : currentDefectCraft.GetConditionalFormat();
                }
            }
            catch (Exception ex)
            {

            }
        }


    }
}
