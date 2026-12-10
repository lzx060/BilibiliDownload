using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Drawing;

namespace BilidownPlus {
    partial class MainWindow {
        string namingRule;
        const string DefaultRule="%title% - %pd%";
        static readonly string[] NameKeys={"title","upnn","uid","aqn","vqn","bv","cid","p","part","pd","pd:YYYY","pd:MM","pd:DD","pd:YYYYMMDD","dd","dd:YYYY","dd:MM","dd:DD","dd:YYYYMMDD","index","index:0","index:00","index:01"};
        static readonly string[] NameLabels={"作品标题","UP 主昵称","UP 主 UID","音质设置","画质设置","BV 号","CID","分 P 序号","分 P 标题","发布时间","发布年","发布月","发布日","发布年月日","入队日期","入队年","入队月","入队日","入队年月日","任务序号","序号从 0 开始","序号从 00 开始","序号从 01 开始"};
        void SetupNaming(FlowLayoutPanel row) {
            string path=Path.Combine(state,"naming-rule.txt");
            if(File.Exists(path)){var s=File.ReadAllText(path);if(s.Length>0)namingRule=s;}
            var open=new Button {Text="命名规则",AutoSize=true};row.Controls.Add(open);
            open.Click+=delegate { EditNaming(path); };
        }
        void CaptureNaming(Job job) {
            job.Rule=namingRule;job.UpName=AuthorFolder(job.Source);job.UpUid=scanUid;
            job.QualityLabel=quality.Text;job.Sound=sound.Text;
            job.Sequence=jobs.Values.Select(j=>j.Sequence).DefaultIfEmpty(0).Max()+1;
            job.AddedDate=DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            job.BaseName=RenderName(job,"",0,"");
        }
        static string RenderName(Job j,string cid,int part,string partTitle) {
            string title=Str(j.Source.Tag,"modules","module_dynamic","major","opus","title");
            if(title=="")title=j.Source.SubItems[1].Text;
            string rule=j.Rule;
            if(string.IsNullOrWhiteSpace(rule)||Regex.Replace(rule,"%[^%]+%","").Contains("%"))throw new FormatException("请填写完整的命名规则");
            string result=Regex.Replace(rule,"%([^%]+)%",m=>{
                string k=m.Groups[1].Value;
                if(!NameKeys.Contains(k))throw new FormatException("未知变量 "+m.Value);
                if(k.StartsWith("pd")||k.StartsWith("dd")){
                    bool publish=k.StartsWith("pd"); DateTime date;
                    if(!DateTime.TryParse(publish?j.Source.SubItems[2].Text:j.AddedDate,CultureInfo.InvariantCulture,DateTimeStyles.None,out date))return "日期未知";
                    string fmt=k.Length==2?(publish?"yyyy-MM-dd HH-mm-ss":"yyyy-MM-dd"):k.Substring(3).Replace("YYYY","yyyy").Replace("DD","dd");
                    return date.ToString(fmt,CultureInfo.InvariantCulture);
                }
                switch(k){
                    case "title":return SafeName(title,58,j.Source.Name);
                    case "upnn":return j.UpName;case "uid":return j.UpUid;
                    case "aqn":return j.Sound;case "vqn":return j.QualityLabel;
                    case "bv":return j.Source.Text=="视频"?j.Source.Name:"";
                    case "cid":return cid;case "p":return part>0?part.ToString():"";case "part":return partTitle;
                    case "index:0":return (j.Sequence-1).ToString();
                    case "index:00":return (j.Sequence-1).ToString("D2");
                    case "index:01":return j.Sequence.ToString("D2");
                    default:return j.Sequence.ToString();
                }
            });
            return SafeName(result,88,j.Source.Name);
        }
        void EditNaming(string path) {
            using(var dlg=new Form {Text="文件命名规则",Font=Font,ClientSize=new Size(630,260),StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){
                var box=new TextBox {Left=18,Top=42,Width=592,MaxLength=220,Text=namingRule??DefaultRule};
                var fields=new ComboBox {Left=18,Top=82,Width=277,DropDownStyle=ComboBoxStyle.DropDownList};
                for(int i=0;i<NameKeys.Length;i++)fields.Items.Add(NameLabels[i]+"   %"+NameKeys[i]+"%");
                fields.SelectedIndex=0;
                var insert=new Button {Left=305,Top=79,Text="插入变量",AutoSize=true};
                insert.Click+=delegate {box.SelectedText="%"+NameKeys[fields.SelectedIndex]+"%";box.Focus();};
                var reset=new Button {Left=414,Top=79,Text="恢复默认",AutoSize=true};
                reset.Click+=delegate {box.Text=DefaultRule;};
                var random=new Button {Left=510,Top=79,Text="随机示例",AutoSize=true};
                var examples=new[]{"%pd:YYYYMMDD% - %title%","%upnn% - %title%","%index:01% - %title% - %pd%","%title% [%uid%] - %dd:YYYYMMDD%"};
                var generator=new Random();
                random.Click+=delegate {box.Text=examples[generator.Next(examples.Length)];};
                var previewName=new Label {Left=18,Top=134,Width=592,Height=63};
                var save=new Button {Left=450,Top=209,Text="保存"}; var cancel=new Button {Left=535,Top=209,Text="取消",DialogResult=DialogResult.Cancel};
                var sample=new Job {Source=new ListViewItem(new[]{"视频","复盘笔记","2026-12-10 15:30:00",""}){Name="BV17x411w7KC"},UpName="示例 UP 主",UpUid="123456",QualityLabel=quality.Text,Sound=sound.Text,AddedDate=DateTime.Today.ToString("yyyy-MM-dd"),Sequence=3};
                Action update=delegate {sample.Rule=box.Text;try{previewName.Text="示例预览"+Environment.NewLine+RenderName(sample,"123456789",2,"第二部分")+".mp4";save.Enabled=true;}catch(FormatException ex){previewName.Text=ex.Message;save.Enabled=false;}};
                box.TextChanged+=delegate {update();};update();
                save.Click+=delegate {try{AtomicText(path,box.Text);namingRule=box.Text;dlg.DialogResult=DialogResult.OK;}catch(IOException ex){MessageBox.Show(dlg,ex.Message);}};
                dlg.Controls.AddRange(new Control[]{new Label{Left=18,Top=15,Width=590,Text="文件名模板（扩展名由导出类型自动添加）"},box,fields,insert,reset,random,previewName,save,cancel});
                dlg.AcceptButton=save;dlg.CancelButton=cancel;dlg.ShowDialog(this);
            }
        }
    }
}
