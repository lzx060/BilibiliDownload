using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BilidownPlus {
    partial class MainWindow {
        Button selectedButton;
        bool countScheduled;
        void ScheduleCount() {
            if(!IsHandleCreated || IsDisposed || countScheduled)return;
            countScheduled=true;
            BeginInvoke(new Action(delegate {
                countScheduled=false;
                int total=worksTable.Items.Count, count=worksTable.CheckedItems.Count;
                worksTable.Columns[0].Text=total>0&&count==total?"☑ 全选":"☐ 全选";
                if(selectedButton!=null)selectedButton.Text="下载选中（"+count+"）";
            }));
        }
        static readonly Dictionary<string,int> failures412=new Dictionary<string,int>();
        static HttpWebResponse OpenStage(HttpWebRequest request,string stage) {
            string name=stage.Contains("/opus/detail")?"读取动态正文":stage.Contains("/playurl")?"读取视频轨道":stage.Contains("/player/wbi/v2")?"读取字幕列表":stage;
            lock(failures412) {
                int count;
                if(failures412.TryGetValue(stage,out count)&&count>=2)
                    throw new IOException(name+"已暂停（连续 HTTP 412），稍后重试");
            }
            try {
                var response=(HttpWebResponse)request.GetResponse();
                lock(failures412) failures412.Remove(stage);
                return response;
            } catch(WebException ex){
                var response=ex.Response as HttpWebResponse;
                if(response==null)throw;
                int code=(int)response.StatusCode; response.Dispose();
                lock(failures412){
                    int count; failures412.TryGetValue(stage,out count);
                    if(code==412)failures412[stage]=count+1;else failures412.Remove(stage);
                }
                throw new IOException(name+"收到 HTTP "+code,ex);
            }
        }
        readonly Button specToggle=new Button {AutoEllipsis=true,Height=28,TextAlign=System.Drawing.ContentAlignment.MiddleLeft};
        bool expanded;
        readonly FlowLayoutPanel specs=new FlowLayoutPanel {Dock=DockStyle.Bottom,AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false};
        readonly Label available=new Label {AutoSize=true,MaximumSize=new System.Drawing.Size(330,0)};
        readonly Button applySpecs=new Button {Text="选择可用规格 ▾",AutoSize=true};
        readonly ContextMenuStrip specMenu=new ContextMenuStrip();
        object currentDash;
        string subtitleInfo="";
        static string Qn(int id) {
            switch(id){case 127:return "8K";case 126:return "杜比视界";case 125:return "HDR";case 120:return "4K";case 116:return "1080P60";case 112:return "1080P+";case 80:return "1080P";case 74:return "720P60";case 64:return "720P";case 32:return "480P";case 16:return "360P";default:return "QN "+id;}
        }
        int QualityCap(){return new[]{127,80,64,32,16,74,112,116,120,125,126,127}[quality.SelectedIndex];}
        void SetupSpecs(Panel parent){
            specs.Controls.Add(specToggle);specs.Controls.Add(available);specs.Controls.Add(applySpecs);parent.Controls.Add(specs);
            parent.SizeChanged+=delegate {specToggle.Width=Math.Max(80,parent.ClientSize.Width-8);available.MaximumSize=new System.Drawing.Size(specToggle.Width,110);};
            specToggle.Click+=delegate {if(currentDash!=null){expanded=!expanded;RenderSpecs();}};
            applySpecs.Click+=delegate {specMenu.Show(applySpecs,0,applySpecs.Height);};
            foreach(var box in new[]{quality,codec,sound})box.SelectedIndexChanged+=delegate{RenderSpecs();};
            Shown+=delegate{ScheduleCount();}; ResetSpecs();
        }
        void ResetSpecs(){specs.Visible=false;expanded=false;available.Visible=false;applySpecs.Visible=false;currentDash=null;subtitleInfo="";applySpecs.Enabled=false;}
        void RenderSpecs(){
            if(currentDash==null)return;
            var videos=Items(currentDash,"video").Where(v=>MediaUrl(v)!="").ToArray();
            string[] sounds=sound.Items.Cast<string>().Skip(1).Where(label=>{
                try{return AudioTrack(currentDash,label)!=null;}catch(InvalidDataException){return false;}
            }).ToArray();
            string warning="";
            try{VideoTrack(currentDash,QualityCap(),codec.Text);}catch(InvalidDataException ex){warning+="\n"+ex.Message;}
            try{AudioTrack(currentDash,sound.Text);}catch(InvalidDataException ex){warning+="\n"+ex.Message;}
            specToggle.Text=(expanded?"▴ ":"▾ ")+(videos.Length==0?"无视频轨":"最高 "+Qn(videos.Max(v=>Number(v,"id"))))+"｜"+string.Join("/",videos.Select(CodecName).Distinct())+"｜"+sounds.Length+" 种音质｜字幕："+subtitleInfo;
            available.Visible=expanded;applySpecs.Visible=expanded;
            available.Text=specPart+" · "+string.Join("、",videos.Select(v=>Qn(Number(v,"id"))+" "+CodecName(v)).Distinct())+
                "\n音质："+(sounds.Length==0?"无可选音轨":string.Join("、",sounds))+"\n字幕："+subtitleInfo+warning;
        }
        void BuildSpecMenu(object dash){
            specMenu.Items.Clear();
            foreach(var v in Items(dash,"video").Where(x=>MediaUrl(x)!="").GroupBy(x=>new {Id=Number(x,"id"),Codec=CodecName(x)}).Select(g=>g.Key)){
                if(!codec.Items.Contains(v.Codec))continue;
                int cap=v.Id;
                string label=Qn(cap)+" "+v.Codec;
                specMenu.Items.Add(label,null,delegate {quality.SelectedItem=quality.Items.Contains(Qn(cap))?Qn(cap):"最高可用";codec.SelectedItem=v.Codec;});
            }
            var audioMenu=new ToolStripMenuItem("音质");
            foreach(string name in sound.Items) {
                try{AudioTrack(dash,name);}catch(InvalidDataException){continue;}
                string choice=name;audioMenu.DropDownItems.Add(choice,null,delegate{sound.SelectedItem=choice;});
            }
            specMenu.Items.Add(audioMenu);
        }
        string specPart;
        async Task LoadSpecs(string bv,string cid,int number,int version){
            specPart="P"+number; specs.Visible=true;specToggle.Text="正在读取 "+specPart+" 规格…";
            try{
                await Task.Delay(300);if(version!=previewVersion)return;
                var play=await Api("/x/player/playurl?bvid="+bv+"&cid="+cid+"&fnval=4048&fourk=1&qn=127",CancellationToken.None);
                if(version!=previewVersion)return;
                var dash=Field(play,"dash");if(dash==null){specToggle.Text="当前账号未取得 "+specPart+" 媒体规格";return;}
                currentDash=dash;subtitleInfo="读取中";BuildSpecMenu(dash);applySpecs.Enabled=true;RenderSpecs();
                try {
                    string key=Mixin(await Api("/x/web-interface/nav",CancellationToken.None,true));
                    if(version!=previewVersion)return;
                    var player=await Api("/x/player/wbi/v2?"+Signed("bvid="+bv+"&cid="+cid,key),CancellationToken.None);
                    if(version!=previewVersion)return;
                    string langs=string.Join("、",Items(player,"subtitle","subtitles").Select(s=>Str(s,"lan_doc")!=""?Str(s,"lan_doc"):Str(s,"lan")).Distinct());
                    subtitleInfo=langs!=""?langs:Equals(Field(player,"subtitle","need_login_subtitle"),true)?"需登录":"无可用字幕";
                }catch(Exception ex){if(version!=previewVersion)return;subtitleInfo="未能读取："+ex.Message;}
                RenderSpecs();
            }catch(Exception ex){if(version==previewVersion)specToggle.Text="规格读取失败："+ex.Message;}
        }
    }
}
