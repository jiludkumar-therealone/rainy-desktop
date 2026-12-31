using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace RainyDesktop
{
    internal sealed class Settings
    {
        sealed class Owner : IWin32Window { public IntPtr Handle { get; set; } }
        public int Duration=75;
        public bool Mute;
        static readonly string FileName=Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),"RainyDesktop","settings.txt");

        public static Settings Load() {
            try {
                string[] parts=File.ReadAllLines(FileName);
                int time;
                bool mute;
                if (parts.Length==2 && int.TryParse(parts[0],out time) && time>=20 && time<=150 &&
                    bool.TryParse(parts[1],out mute))
                    return new Settings{Duration=time,Mute=mute};
            } catch (IOException) {} catch (UnauthorizedAccessException) {}
            return new Settings();
        }
        public void Edit(IntPtr owner) {
            using (Form form=new Form { Text="Rainy Desktop", Font=new Font("Segoe UI",10),
                ClientSize=new Size(388,205),FormBorderStyle=FormBorderStyle.FixedDialog,
                MaximizeBox=false,MinimizeBox=false,StartPosition=FormStartPosition.CenterScreen,
                AutoScaleDimensions=new SizeF(96,96),AutoScaleMode=AutoScaleMode.Dpi }) {
                var time=new TrackBar { Minimum=20,Maximum=150,Value=Duration,TickFrequency=10,
                    Left=15,Top=47,Width=358,LargeChange=10 };
                var speedLabel=new Label { Left=22,Top=19,Width=345 };
                EventHandler refresh=delegate {
                    speedLabel.Text="Water rise time     " + time.Value + " seconds";
                };
                time.ValueChanged+=refresh;
                refresh(null,null);
                var mute=new CheckBox { Text="Mute rain and splashes",Checked=Mute,
                    AutoSize=true,Left=23,Top=104 };
                var reset=new Button { Text="Defaults",Left=23,Top=152,Width=93,Height=32 };
                reset.Click+=delegate { time.Value=75; mute.Checked=false; };
                var save=new Button { Text="Save",Left=172,Top=152,Width=93,Height=32 };
                save.Click+=delegate {
                    try {
                        Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                        File.WriteAllLines(FileName,new[]{time.Value.ToString(),mute.Checked.ToString()});
                        form.DialogResult=DialogResult.OK;
                    } catch (Exception ex) { MessageBox.Show(form,ex.Message,"Could not save settings"); }
                };
                var cancel=new Button { Text="Cancel",Left=273,Top=152,Width=93,Height=32,DialogResult=DialogResult.Cancel };
                form.Controls.AddRange(new Control[]{speedLabel,time,mute,reset,save,cancel});
                form.AcceptButton=save; form.CancelButton=cancel;
                if (owner==IntPtr.Zero) form.ShowDialog();
                else form.ShowDialog(new Owner { Handle=owner });
            }
        }
    }
}
