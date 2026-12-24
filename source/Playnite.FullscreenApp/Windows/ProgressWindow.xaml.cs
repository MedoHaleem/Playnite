using Playnite.Controls;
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
using System.Windows.Shapes;

namespace Playnite.FullscreenApp.Windows
{
    /// <summary>
    /// Interaction logic for ProgressWindow.xaml
    /// </summary>
    public partial class ProgressWindow : WindowBase
    {
        public ProgressWindow() : base()
        {
            InitializeComponent();
            // Lets themes stop their endless animations, which would otherwise keep rendering of the application running.
            Closed += (_, __) => ProgressMain.IsIndeterminate = false;
            WindowTools.ConfigureChildWindow(this);
        }
    }
}
