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
        public bool Mute, Storm, Lightning;
        static readonly string FileName=Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData),"RainyDesktop","settings.txt");

        public static Settings Load(string path=null) {
            try {
                string[] parts=File.ReadAllLines(path ?? FileName);
                int time;
                bool mute;
                if (parts.Length>=2 && int.TryParse(parts[0],out time) && time>=20 && time<=150 &&
                    bool.TryParse(parts[1],out mute)) {
                    var result=new Settings{Duration=time,Mute=mute};
                    if (parts.Length>2) bool.TryParse(parts[2],out result.Storm);
                    if (parts.Length>3) bool.TryParse(parts[3],out result.Lightning);
                    return result;
                }
            } catch (IOException) {} catch (UnauthorizedAccessException) {}
            return new Settings();
        }
        public void Save(string path=null) {
            path=path ?? FileName;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllLines(path,new[]{Duration.ToString(),Mute.ToString(),Storm.ToString(),Lightning.ToString()});
        }
        public void Edit(IntPtr owner) {
            using (Form form=new Form { Text="Rainy Desktop", Font=new Font("Segoe UI",10),
                ClientSize=new Size(388,245),FormBorderStyle=FormBorderStyle.FixedDialog,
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
                var mute=new CheckBox { Text="Mute all sounds",Checked=Mute,
                    AutoSize=true,Left=23,Top=103 };
                var storm=new CheckBox { Text="Storm Mode",Checked=Storm,
                    AutoSize=true,Left=201,Top=103 };
                var lightning=new CheckBox { Text="Lightning flashes",Checked=Lightning,
                    AutoSize=true,Left=23,Top=141 };
                var reset=new Button { Text="Defaults",Left=23,Top=192,Width=93,Height=32 };
                reset.Click+=delegate { time.Value=75; mute.Checked=storm.Checked=lightning.Checked=false; };
                var save=new Button { Text="Save",Left=172,Top=192,Width=93,Height=32 };
                save.Click+=delegate {
                    try {
                        new Settings {Duration=time.Value,Mute=mute.Checked,Storm=storm.Checked,
                            Lightning=lightning.Checked}.Save();
                        form.DialogResult=DialogResult.OK;
                    } catch (Exception ex) { MessageBox.Show(form,ex.Message,"Could not save settings"); }
                };
                var cancel=new Button { Text="Cancel",Left=273,Top=192,Width=93,Height=32,DialogResult=DialogResult.Cancel };
                form.Controls.AddRange(new Control[]{speedLabel,time,mute,storm,lightning,reset,save,cancel});
                form.AcceptButton=save; form.CancelButton=cancel;
                if (owner==IntPtr.Zero) form.ShowDialog();
                else form.ShowDialog(new Owner { Handle=owner });
            }
        }
    }
}
