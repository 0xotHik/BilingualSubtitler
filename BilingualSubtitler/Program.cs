using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BilingualSubtitler
{
    static class Program
    {
        /// <summary>
        /// Главная точка входа для приложения.
        /// </summary>
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // Язык интерфейса и переводы (Localization\*.en.txt)
            Loc.InitializeFromSettings();

            var mainForm = new MainForm();
            Application.Run(mainForm);
        }
    }
}
