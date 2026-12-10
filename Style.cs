using System;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;

namespace BilidownPlus {
    partial class MainWindow {
        static readonly Color Accent=Color.FromArgb(0,103,153), Ink=Color.FromArgb(35,49,61);
        readonly Label settingsSummary=Caption("");
        void UpdateSettingsSummary(){
            var names=new[]{"视频","封面","字幕","音频","无声视频"};
            settingsSummary.Text=quality.Text+" · "+codec.Text+" · 音质 "+sound.Text+" · "+
                string.Join("＋",names.Where((n,i)=>(selectedExports&(1<<i))!=0));
        }
        void ApplyTheme(Control parent){
            if(parent==this){BackColor=Color.FromArgb(245,247,249);ForeColor=Ink;}
            foreach(Control child in parent.Controls){
                var b=child as Button;
                if(b!=null){
                    b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderColor=Color.FromArgb(195,205,212);
                    b.BackColor=Color.White;b.ForeColor=Ink;
                    if(b==selectedButton){b.BackColor=Accent;b.ForeColor=Color.White;b.FlatAppearance.BorderColor=Accent;}
                }
                var list=child as ListView;
                if(list!=null){list.BackColor=Color.White;list.ForeColor=Ink;list.BorderStyle=BorderStyle.FixedSingle;}
                ApplyTheme(child);
            }
        }
        static void HighlightSelection(ListView list){
            list.OwnerDraw=true;
            list.DrawColumnHeader+=(s,e)=>e.DrawDefault=true;
            list.DrawItem+=(s,e)=>{if(list.View!=View.Details)e.DrawDefault=true;};
            list.DrawSubItem+=(s,e)=>{
                if(!e.Item.Selected){e.DrawDefault=true;return;}
                Rectangle r=e.Bounds;
                if(e.ColumnIndex==0)r.Width=list.Columns[0].Width;
                using(var bg=new SolidBrush(Color.FromArgb(218,239,249)))e.Graphics.FillRectangle(bg,r);
                if(e.ColumnIndex==0 && list.CheckBoxes){
                    var state=e.Item.Checked?CheckBoxState.CheckedNormal:CheckBoxState.UncheckedNormal;
                    var size=CheckBoxRenderer.GetGlyphSize(e.Graphics,state);
                    CheckBoxRenderer.DrawCheckBox(e.Graphics,new Point(r.Left+3,r.Top+(r.Height-size.Height)/2),state);
                    r.X+=size.Width+5;r.Width-=size.Width+5;
                }
                TextRenderer.DrawText(e.Graphics,e.SubItem.Text,list.Font,r,Ink,
                    TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);
            };
        }
        readonly TextBox failureText=new TextBox {Dock=DockStyle.Fill,ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical};
        readonly Panel failurePanel=new Panel {Dock=DockStyle.Bottom,Height=68,Padding=new Padding(4),Visible=false};
        void SetupQueueDetails(TabPage page){
            var copy=new Button {Text="复制错误",Dock=DockStyle.Right,Width=90};
            failurePanel.Controls.Add(failureText);failurePanel.Controls.Add(copy);page.Controls.Add(failurePanel);
            downloads.HideSelection=false;downloads.MultiSelect=false;
            downloads.Columns[1].Width=70;downloads.Columns[2].Width=85;downloads.Columns[3].Width=200;
            downloads.SelectedIndexChanged+=delegate {UpdateFailure();};
            copy.Click+=delegate {
                if(failureText.TextLength==0)return;
                try{Clipboard.SetText(failureText.Text);}
                catch(System.Runtime.InteropServices.ExternalException){failureText.Focus();failureText.SelectAll();}
            };
        }
        void UpdateFailure(){
            var row=downloads.SelectedItems.Count==1?downloads.SelectedItems[0]:null;
            var job=row==null?null:row.Tag as Job;
            bool failed=job!=null && job.Status!=null && job.Status.StartsWith("失败");
            failureText.Text=failed?job.Status:"";failurePanel.Visible=failed;
        }
        void SetStatus(Job job,string value){
            job.Status=value??"";job.Row.Tag=job;job.Row.UseItemStyleForSubItems=false;
            string display=job.Status; Color color=Accent;
            if(display.StartsWith("失败")){
                var http=Regex.Match(display,@"(?:HTTP\s*|\()([45]\d{2})\b",RegexOptions.IgnoreCase);
                display="! 失败"+(http.Success?" · HTTP "+http.Groups[1].Value:"");
                color=Color.Firebrick;
            }else if(display.StartsWith("已归档")){display="✓ "+display;color=Color.DarkGreen;}
            else if(display.Contains("排队") || display.Contains("等待")){display="◷ "+display;color=Color.FromArgb(146,91,0);}
            else display="↓ "+(display.StartsWith("视频 ")||display.StartsWith("音频 ")?"下载中 · ":"")+display;
            job.Row.SubItems[3].Text=display;job.Row.SubItems[3].ForeColor=color;
            if(job.Row.Selected)UpdateFailure();
        }
    }
}
