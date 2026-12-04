namespace Frame_Core
{
    partial class Drive_Form
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.label1 = new System.Windows.Forms.Label();
            this.DriveCapacityLimit = new System.Windows.Forms.NumericUpDown();
            this.label2 = new System.Windows.Forms.Label();
            this.IsAlarm = new System.Windows.Forms.CheckBox();
            this.IsAutoCleanup = new System.Windows.Forms.CheckBox();
            this.diverRichText = new System.Windows.Forms.RichTextBox();
            this.label3 = new System.Windows.Forms.Label();
            this.comDiverName = new System.Windows.Forms.ComboBox();
            this.Btn_Divercfg = new System.Windows.Forms.Button();
            this.Btn_Save = new System.Windows.Forms.Button();
            this.richTextAlarm = new System.Windows.Forms.RichTextBox();
            this.groupRetention = new System.Windows.Forms.GroupBox();
            this.labelTarget = new System.Windows.Forms.Label();
            this.CleanupTargetPercent = new System.Windows.Forms.NumericUpDown();
            this.labelBuffer = new System.Windows.Forms.Label();
            this.CleanupWarningBufferMinutes = new System.Windows.Forms.NumericUpDown();
            this.labelRetry = new System.Windows.Forms.Label();
            this.CleanupRetryMinutes = new System.Windows.Forms.NumericUpDown();
            this.labelBackoff = new System.Windows.Forms.Label();
            this.CleanupNoProgressBackoffMinutes = new System.Windows.Forms.NumericUpDown();
            this.labelReviewed = new System.Windows.Forms.Label();
            this.RetainReviewedDays = new System.Windows.Forms.NumericUpDown();
            this.labelReviewNg = new System.Windows.Forms.Label();
            this.RetainReviewNgDays = new System.Windows.Forms.NumericUpDown();
            this.labelPendingWarn = new System.Windows.Forms.Label();
            this.PendingReviewWarnCount = new System.Windows.Forms.NumericUpDown();
            ((System.ComponentModel.ISupportInitialize)(this.DriveCapacityLimit)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.CleanupTargetPercent)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.CleanupWarningBufferMinutes)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.CleanupRetryMinutes)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.CleanupNoProgressBackoffMinutes)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.RetainReviewedDays)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.RetainReviewNgDays)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.PendingReviewWarnCount)).BeginInit();
            this.SuspendLayout();
            // 
            // label1
            // 
            this.label1.AutoSize = true;
            this.label1.Location = new System.Drawing.Point(23, 332);
            this.label1.Name = "label1";
            this.label1.Size = new System.Drawing.Size(101, 12);
            this.label1.TabIndex = 1;
            this.label1.Text = "磁盘容量上限值：";
            // 
            // DriveCapacityLimit
            // 
            this.DriveCapacityLimit.Location = new System.Drawing.Point(130, 327);
            this.DriveCapacityLimit.Minimum = new decimal(new int[] {
            1,
            0,
            0,
            0});
            this.DriveCapacityLimit.Maximum = new decimal(new int[] {
            90,
            0,
            0,
            0});
            this.DriveCapacityLimit.Name = "DriveCapacityLimit";
            this.DriveCapacityLimit.Size = new System.Drawing.Size(87, 21);
            this.DriveCapacityLimit.TabIndex = 2;
            // 
            // label2
            // 
            this.label2.AutoSize = true;
            this.label2.Location = new System.Drawing.Point(227, 336);
            this.label2.Name = "label2";
            this.label2.Size = new System.Drawing.Size(11, 12);
            this.label2.TabIndex = 3;
            this.label2.Text = "%";
            // 
            // IsAlarm
            // 
            this.IsAlarm.AutoSize = true;
            this.IsAlarm.Location = new System.Drawing.Point(25, 364);
            this.IsAlarm.Name = "IsAlarm";
            this.IsAlarm.Size = new System.Drawing.Size(72, 16);
            this.IsAlarm.TabIndex = 4;
            this.IsAlarm.Text = "是否报警";
            this.IsAlarm.UseVisualStyleBackColor = true;
            //
            // IsAutoCleanup
            //
            this.IsAutoCleanup.AutoSize = true;
            this.IsAutoCleanup.Location = new System.Drawing.Point(150, 364);
            this.IsAutoCleanup.Name = "IsAutoCleanup";
            this.IsAutoCleanup.Size = new System.Drawing.Size(168, 16);
            this.IsAutoCleanup.TabIndex = 12;
            this.IsAutoCleanup.Text = "达到上限自动清理旧图";
            this.IsAutoCleanup.UseVisualStyleBackColor = true;
            //
            // diverRichText
            //
            this.diverRichText.BackColor = System.Drawing.SystemColors.Menu;
            this.diverRichText.Location = new System.Drawing.Point(25, 122);
            this.diverRichText.Name = "diverRichText";
            this.diverRichText.Size = new System.Drawing.Size(432, 147);
            this.diverRichText.TabIndex = 5;
            this.diverRichText.Text = "";
            // 
            // label3
            // 
            this.label3.AutoSize = true;
            this.label3.Location = new System.Drawing.Point(23, 88);
            this.label3.Name = "label3";
            this.label3.Size = new System.Drawing.Size(53, 12);
            this.label3.TabIndex = 6;
            this.label3.Text = "磁盘信息";
            // 
            // comDiverName
            // 
            this.comDiverName.FormattingEnabled = true;
            this.comDiverName.Location = new System.Drawing.Point(25, 292);
            this.comDiverName.Name = "comDiverName";
            this.comDiverName.Size = new System.Drawing.Size(121, 20);
            this.comDiverName.TabIndex = 7;
            this.comDiverName.SelectedIndexChanged += new System.EventHandler(this.comDiverName_SelectedIndexChanged);
            // 
            // Btn_Divercfg
            // 
            this.Btn_Divercfg.Location = new System.Drawing.Point(229, 548);
            this.Btn_Divercfg.Name = "Btn_Divercfg";
            this.Btn_Divercfg.Size = new System.Drawing.Size(109, 23);
            this.Btn_Divercfg.TabIndex = 9;
            this.Btn_Divercfg.Text = "磁盘更换确认";
            this.Btn_Divercfg.UseVisualStyleBackColor = true;
            this.Btn_Divercfg.Click += new System.EventHandler(this.Btn_Divercfg_Click);
            // 
            // Btn_Save
            // 
            this.Btn_Save.Location = new System.Drawing.Point(390, 548);
            this.Btn_Save.Name = "Btn_Save";
            this.Btn_Save.Size = new System.Drawing.Size(75, 23);
            this.Btn_Save.TabIndex = 10;
            this.Btn_Save.Text = "保存参数";
            this.Btn_Save.UseVisualStyleBackColor = true;
            this.Btn_Save.Click += new System.EventHandler(this.Btn_Save_Click);
            // 
            // richTextAlarm
            // 
            this.richTextAlarm.Font = new System.Drawing.Font("思源黑体 CN Regular", 15.75F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(134)));
            this.richTextAlarm.Location = new System.Drawing.Point(25, 12);
            this.richTextAlarm.Name = "richTextAlarm";
            this.richTextAlarm.Size = new System.Drawing.Size(440, 47);
            this.richTextAlarm.TabIndex = 11;
            this.richTextAlarm.Text = "";
            //
            // groupRetention
            //
            this.groupRetention.Controls.Add(this.labelTarget);
            this.groupRetention.Controls.Add(this.CleanupTargetPercent);
            this.groupRetention.Controls.Add(this.labelBuffer);
            this.groupRetention.Controls.Add(this.CleanupWarningBufferMinutes);
            this.groupRetention.Controls.Add(this.labelRetry);
            this.groupRetention.Controls.Add(this.CleanupRetryMinutes);
            this.groupRetention.Controls.Add(this.labelBackoff);
            this.groupRetention.Controls.Add(this.CleanupNoProgressBackoffMinutes);
            this.groupRetention.Controls.Add(this.labelReviewed);
            this.groupRetention.Controls.Add(this.RetainReviewedDays);
            this.groupRetention.Controls.Add(this.labelReviewNg);
            this.groupRetention.Controls.Add(this.RetainReviewNgDays);
            this.groupRetention.Controls.Add(this.labelPendingWarn);
            this.groupRetention.Controls.Add(this.PendingReviewWarnCount);
            this.groupRetention.Location = new System.Drawing.Point(25, 388);
            this.groupRetention.Name = "groupRetention";
            this.groupRetention.Size = new System.Drawing.Size(440, 145);
            this.groupRetention.TabIndex = 13;
            this.groupRetention.TabStop = false;
            this.groupRetention.Text = "图片保留策略（自动清理）";
            //
            // labelTarget
            //
            this.labelTarget.AutoSize = true;
            this.labelTarget.Location = new System.Drawing.Point(15, 25);
            this.labelTarget.Name = "labelTarget";
            this.labelTarget.Size = new System.Drawing.Size(77, 12);
            this.labelTarget.Text = "清理目标 %：";
            //
            // CleanupTargetPercent
            //
            this.CleanupTargetPercent.Location = new System.Drawing.Point(115, 22);
            this.CleanupTargetPercent.Minimum = new decimal(new int[] { 1, 0, 0, 0 });
            this.CleanupTargetPercent.Maximum = new decimal(new int[] { 90, 0, 0, 0 });
            this.CleanupTargetPercent.Name = "CleanupTargetPercent";
            this.CleanupTargetPercent.Size = new System.Drawing.Size(65, 21);
            this.CleanupTargetPercent.TabIndex = 14;
            //
            // labelBuffer
            //
            this.labelBuffer.AutoSize = true;
            this.labelBuffer.Location = new System.Drawing.Point(15, 53);
            this.labelBuffer.Name = "labelBuffer";
            this.labelBuffer.Size = new System.Drawing.Size(77, 12);
            this.labelBuffer.Text = "警告等待(分)：";
            //
            // CleanupWarningBufferMinutes
            //
            this.CleanupWarningBufferMinutes.Location = new System.Drawing.Point(115, 50);
            this.CleanupWarningBufferMinutes.Maximum = new decimal(new int[] { 600, 0, 0, 0 });
            this.CleanupWarningBufferMinutes.Name = "CleanupWarningBufferMinutes";
            this.CleanupWarningBufferMinutes.Size = new System.Drawing.Size(65, 21);
            this.CleanupWarningBufferMinutes.TabIndex = 15;
            //
            // labelRetry
            //
            this.labelRetry.AutoSize = true;
            this.labelRetry.Location = new System.Drawing.Point(15, 81);
            this.labelRetry.Name = "labelRetry";
            this.labelRetry.Size = new System.Drawing.Size(77, 12);
            this.labelRetry.Text = "清理间隔(分)：";
            //
            // CleanupRetryMinutes
            //
            this.CleanupRetryMinutes.Location = new System.Drawing.Point(115, 78);
            this.CleanupRetryMinutes.Maximum = new decimal(new int[] { 600, 0, 0, 0 });
            this.CleanupRetryMinutes.Name = "CleanupRetryMinutes";
            this.CleanupRetryMinutes.Size = new System.Drawing.Size(65, 21);
            this.CleanupRetryMinutes.TabIndex = 16;
            //
            // labelBackoff
            //
            this.labelBackoff.AutoSize = true;
            this.labelBackoff.Location = new System.Drawing.Point(15, 109);
            this.labelBackoff.Name = "labelBackoff";
            this.labelBackoff.Size = new System.Drawing.Size(89, 12);
            this.labelBackoff.Text = "无进展退避(分)：";
            //
            // CleanupNoProgressBackoffMinutes
            //
            this.CleanupNoProgressBackoffMinutes.Location = new System.Drawing.Point(115, 106);
            this.CleanupNoProgressBackoffMinutes.Maximum = new decimal(new int[] { 1440, 0, 0, 0 });
            this.CleanupNoProgressBackoffMinutes.Name = "CleanupNoProgressBackoffMinutes";
            this.CleanupNoProgressBackoffMinutes.Size = new System.Drawing.Size(65, 21);
            this.CleanupNoProgressBackoffMinutes.TabIndex = 17;
            //
            // labelReviewed
            //
            this.labelReviewed.AutoSize = true;
            this.labelReviewed.Location = new System.Drawing.Point(210, 25);
            this.labelReviewed.Name = "labelReviewed";
            this.labelReviewed.Size = new System.Drawing.Size(101, 12);
            this.labelReviewed.Text = "复检OK/忽略(天)：";
            //
            // RetainReviewedDays
            //
            this.RetainReviewedDays.Location = new System.Drawing.Point(345, 22);
            this.RetainReviewedDays.Maximum = new decimal(new int[] { 3650, 0, 0, 0 });
            this.RetainReviewedDays.Name = "RetainReviewedDays";
            this.RetainReviewedDays.Size = new System.Drawing.Size(65, 21);
            this.RetainReviewedDays.TabIndex = 18;
            //
            // labelReviewNg
            //
            this.labelReviewNg.AutoSize = true;
            this.labelReviewNg.Location = new System.Drawing.Point(210, 53);
            this.labelReviewNg.Name = "labelReviewNg";
            this.labelReviewNg.Size = new System.Drawing.Size(113, 12);
            this.labelReviewNg.Text = "复检NG(天,0永久)：";
            //
            // RetainReviewNgDays
            //
            this.RetainReviewNgDays.Location = new System.Drawing.Point(345, 50);
            this.RetainReviewNgDays.Maximum = new decimal(new int[] { 3650, 0, 0, 0 });
            this.RetainReviewNgDays.Name = "RetainReviewNgDays";
            this.RetainReviewNgDays.Size = new System.Drawing.Size(65, 21);
            this.RetainReviewNgDays.TabIndex = 19;
            //
            // labelPendingWarn
            //
            this.labelPendingWarn.AutoSize = true;
            this.labelPendingWarn.Location = new System.Drawing.Point(210, 81);
            this.labelPendingWarn.Name = "labelPendingWarn";
            this.labelPendingWarn.Size = new System.Drawing.Size(101, 12);
            this.labelPendingWarn.Text = "待检告警数量：";
            //
            // PendingReviewWarnCount
            //
            this.PendingReviewWarnCount.Location = new System.Drawing.Point(345, 78);
            this.PendingReviewWarnCount.Maximum = new decimal(new int[] { 100000, 0, 0, 0 });
            this.PendingReviewWarnCount.Name = "PendingReviewWarnCount";
            this.PendingReviewWarnCount.Size = new System.Drawing.Size(65, 21);
            this.PendingReviewWarnCount.TabIndex = 20;
            //
            // Drive_Form
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(478, 585);
            this.Controls.Add(this.groupRetention);
            this.Controls.Add(this.richTextAlarm);
            this.Controls.Add(this.Btn_Save);
            this.Controls.Add(this.Btn_Divercfg);
            this.Controls.Add(this.comDiverName);
            this.Controls.Add(this.label3);
            this.Controls.Add(this.diverRichText);
            this.Controls.Add(this.IsAlarm);
            this.Controls.Add(this.IsAutoCleanup);
            this.Controls.Add(this.label2);
            this.Controls.Add(this.DriveCapacityLimit);
            this.Controls.Add(this.label1);
            this.MaximizeBox = false;
            this.MaximumSize = new System.Drawing.Size(494, 624);
            this.MinimizeBox = false;
            this.MinimumSize = new System.Drawing.Size(494, 624);
            this.Name = "Drive_Form";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "Drive_Form";
            this.FormClosed += new System.Windows.Forms.FormClosedEventHandler(this.Drive_Form_FormClosed);
            this.Load += new System.EventHandler(this.Drive_Form_Load);
            ((System.ComponentModel.ISupportInitialize)(this.DriveCapacityLimit)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.CleanupTargetPercent)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.CleanupWarningBufferMinutes)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.CleanupRetryMinutes)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.CleanupNoProgressBackoffMinutes)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.RetainReviewedDays)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.RetainReviewNgDays)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.PendingReviewWarnCount)).EndInit();
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion
        private System.Windows.Forms.Label label1;
        private System.Windows.Forms.NumericUpDown DriveCapacityLimit;
        private System.Windows.Forms.Label label2;
        private System.Windows.Forms.CheckBox IsAlarm;
        private System.Windows.Forms.CheckBox IsAutoCleanup;
        private System.Windows.Forms.RichTextBox diverRichText;
        private System.Windows.Forms.Label label3;
        private System.Windows.Forms.ComboBox comDiverName;
        private System.Windows.Forms.Button Btn_Divercfg;
        private System.Windows.Forms.Button Btn_Save;
        private System.Windows.Forms.RichTextBox richTextAlarm;
        private System.Windows.Forms.GroupBox groupRetention;
        private System.Windows.Forms.Label labelTarget;
        private System.Windows.Forms.NumericUpDown CleanupTargetPercent;
        private System.Windows.Forms.Label labelBuffer;
        private System.Windows.Forms.NumericUpDown CleanupWarningBufferMinutes;
        private System.Windows.Forms.Label labelRetry;
        private System.Windows.Forms.NumericUpDown CleanupRetryMinutes;
        private System.Windows.Forms.Label labelBackoff;
        private System.Windows.Forms.NumericUpDown CleanupNoProgressBackoffMinutes;
        private System.Windows.Forms.Label labelReviewed;
        private System.Windows.Forms.NumericUpDown RetainReviewedDays;
        private System.Windows.Forms.Label labelReviewNg;
        private System.Windows.Forms.NumericUpDown RetainReviewNgDays;
        private System.Windows.Forms.Label labelPendingWarn;
        private System.Windows.Forms.NumericUpDown PendingReviewWarnCount;
    }
}