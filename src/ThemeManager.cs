using System;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
namespace ShutdownTimer
{
    public sealed class ThemeManager
    {
        public string Current { get; private set; }
        public void Apply(string preview)
        {
            bool dark = false;
            if (preview != null) dark = preview == "dark";
            else
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                        dark = key != null && Convert.ToInt32(key.GetValue("AppsUseLightTheme", 1)) == 0;
                }
                catch { dark = false; }
            }
            var r = Application.Current.Resources;
            if (SystemParameters.HighContrast && preview == null)
            {
                Current = "高对比度";
                Set(r,"Bg",SystemColors.WindowColor); Set(r,"Surface",SystemColors.ControlColor);
                Set(r,"Ink",SystemColors.WindowTextColor); Set(r,"Muted",SystemColors.WindowTextColor);
                Set(r,"Accent",SystemColors.HighlightColor); Set(r,"AccentInk",SystemColors.HighlightTextColor);
                Set(r,"Line",SystemColors.WindowTextColor); Set(r,"RingTrack",SystemColors.ControlDarkColor);
                Set(r,"Danger",SystemColors.WindowTextColor); Set(r,"Warning",SystemColors.HighlightColor);
                return;
            }
            Current = dark ? "深色" : "浅色";
            string[] names = {"Bg","Surface","Ink","Muted","Accent","AccentInk","Line","RingTrack","Danger","Warning"};
            string[] light = {"#F8F9F6","#FFFFFF","#24312D","#60736B","#26765F","#FFFFFF","#DCE4DD","#E2E9E1","#AA382F","#956008"};
            string[] night = {"#171C20","#20272D","#E8EEF1","#A0ABB3","#70D5BA","#102A23","#344047","#2C363D","#FFA99D","#EFBE6A"};
            for (int i = 0; i < names.Length; i++) Set(r, names[i], (Color)ColorConverter.ConvertFromString((dark ? night : light)[i]));
        }
        private static void Set(ResourceDictionary dictionary, string name, Color color)
        {
            var brush = new SolidColorBrush(color); brush.Freeze(); dictionary[name] = brush;
        }
    }
}
