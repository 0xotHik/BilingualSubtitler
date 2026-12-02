using Nikse.SubtitleEdit.Core.ContainerFormats.Matroska;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace BilingualSubtitler
{
    public partial class CreateAiSubtitlesForm : Form
    {
        public CreateAiSubtitlesForm()
        {
            InitializeComponent();
            Loc.ApplyTo(this);
        }


        private void primarySubtitlesOpenOrCloseButton_Click(object sender, EventArgs e)
        {
            
        }
    }
}
