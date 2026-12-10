using System;
using System.IO;
using System.Threading;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;

namespace BilidownPlus {
    partial class MainWindow {
        void CheckVisible() {
            bool check=worksTable.CheckedItems.Count<worksTable.Items.Count;
            worksTable.BeginUpdate();
            try { foreach(ListViewItem item in worksTable.Items)item.Checked=check; }
            finally {worksTable.EndUpdate();ScheduleCount();}
        }
        static string SafeName(string value,int limit,string fallback) {
            string name=Regex.Replace(value??"",@"\s+"," ").Trim();
            foreach(char c in Path.GetInvalidFileNameChars())name=name.Replace(c,'_');
            if(name.Length>limit)name=name.Substring(0,limit);
            if(name.Length>0 && char.IsHighSurrogate(name[name.Length-1]))name=name.Substring(0,name.Length-1);
            name=name.TrimEnd(' ','.');
            if(name.Length==0)return fallback;
            return Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)",RegexOptions.IgnoreCase)?"_"+name:name;
        }
        static string Author(ListViewItem item) {
            string author=Str(item.Tag,"modules","module_author","name");
            return author.Length>0?author:Str(item.Tag,"author");
        }
        string AuthorFolder(ListViewItem item) {
            string name=Author(item);
            if(name.Length==0)name=catalog.Values.Select(Author).FirstOrDefault(n=>n.Length>0);
            return SafeName(name,32,scanUid);
        }
        static string FileStem(ListViewItem item) {
            string title=Str(item.Tag,"modules","module_dynamic","major","opus","title");
            if(title.Length==0)title=item.SubItems[1].Text;
            return SafeName(title,58,item.Name)+" - "+SafeName(item.SubItems[2].Text.Replace(':','-'),20,"时间未知");
        }
        readonly WebView2 preview=new WebView2 {Dock=DockStyle.Fill};
        readonly Label previewTitle=new Label {Dock=DockStyle.Top,Height=50,AutoEllipsis=true,Text="选择一条作品以预览"};
        int previewVersion;
        Task previewInit;
        void SetupPreview(TabPage tab) {
            var split=new SplitContainer {Dock=DockStyle.Fill,Width=940,SplitterDistance=555};
            tab.Controls.Add(split);split.Panel1.Controls.Add(worksTable);
            split.Panel2.Controls.Add(preview);SetupPartList(split.Panel2);split.Panel2.Controls.Add(previewTitle); SetupSpecs(split.Panel2);
            worksTable.Columns[0].Width=78;
            worksTable.ColumnClick+=(s,e)=>{if(e.Column==0)CheckVisible();};
            HighlightSelection(worksTable);HighlightSelection(partList);
            worksTable.HideSelection=false;worksTable.MultiSelect=false;
            worksTable.SelectedIndexChanged+=async delegate {await UpdatePreview(tab);};
            tab.VisibleChanged+=async delegate {await UpdatePreview(tab);};
        }
        readonly ListView partList=new ListView { Dock=DockStyle.Top,Height=110,View=View.Details,
            FullRowSelect=true,HideSelection=false,MultiSelect=false,CheckBoxes=true,Visible=false };
        readonly Dictionary<string,HashSet<string>> choices=new Dictionary<string,HashSet<string>>();
        readonly Label partCount=new Label {Dock=DockStyle.Top,Height=23,Visible=false};
        string partVideo;
        string[] SelectedParts(string bv) {
            HashSet<string> selected;
            return choices.TryGetValue(bv,out selected)?selected.ToArray():null;
        }
        static bool CoversParts(string[] archived,string[] requested) {
            return archived==null || (requested!=null && !requested.Except(archived).Any());
        }
        void SetupPartList(Panel parent) {
            parent.Controls.Add(partList);parent.Controls.Add(partCount);
            partList.Columns.Add("下载",66);
            partList.Columns.Add("分 P 标题",240);
            partList.ItemCheck+=(s,e)=>{
                if(partVideo==null)return;
                HashSet<string> selected;
                if(!choices.TryGetValue(partVideo,out selected))
                    choices[partVideo]=selected=new HashSet<string>(partList.Items.Cast<ListViewItem>().Where(r=>r.Checked).Select(r=>r.Name));
                string cid=partList.Items[e.Index].Name;
                if(e.NewValue==CheckState.Checked)selected.Add(cid);else selected.Remove(cid);
                partCount.Text="已勾选 "+selected.Count+" / "+partList.Items.Count+" P";
                if(selected.Count==partList.Items.Count)choices.Remove(partVideo);
            };
            partList.ItemSelectionChanged+=async (s,e)=>{
                if(e.IsSelected && partVideo!=null)await PreviewPart(partVideo,e.Item);
            };
        }
        void PopulateParts(ListViewItem work,object[] pages) {
            if(pages.Length==0)throw new InvalidDataException("未取得分 P");
            var selected=SelectedParts(work.Name);
            foreach(var page in pages){
                string cid=Str(page,"cid");
                var row=new ListViewItem(new[]{"P"+Str(page,"page"),Str(page,"part")})
                    {Name=cid,Tag=Number(page,"page"),Checked=selected==null || selected.Contains(cid)};
                partList.Items.Add(row);
            }
            work.SubItems[3].Text=pages.Length+" P";
            partList.Visible=true;
            partCount.Text="已勾选 "+partList.CheckedItems.Count+" / "+pages.Length+" P";partCount.Visible=true;
            partList.Height=Math.Min(108,30+pages.Length*24);
            partVideo=work.Name;
            partList.Items[0].Selected=true;
        }
        async Task PreviewPart(string bv,ListViewItem row) {
            int number=(int)row.Tag,version=++previewVersion;
            ResetSpecs();
            previewTitle.Text="正在预览 P"+number+" · "+row.SubItems[1].Text;
            var specsTask=LoadSpecs(bv,row.Name,number,version);
            try{
                if(previewInit==null)previewInit=InitializePreview();
                await previewInit;
                if(version!=previewVersion || IsDisposed)return;
                preview.CoreWebView2.Navigate("https://player.bilibili.com/player.html?bvid="+Uri.EscapeDataString(bv)+"&cid="+Uri.EscapeDataString(row.Name)+"&page="+number+"&autoplay=0");
            }catch(Exception ex){
                if(previewInit!=null && previewInit.IsFaulted)previewInit=null;
                if(version==previewVersion && !IsDisposed)previewTitle.Text="播放器加载失败："+ex.Message;
            }
            await specsTask;
        }
        async Task InitializePreview() {
            preview.CreationProperties=new CoreWebView2CreationProperties {UserDataFolder=Path.Combine(state,"AccountProfile")};
            await preview.EnsureCoreWebView2Async(null);
            preview.CoreWebView2.NewWindowRequested+=(s,e)=>e.Handled=true;
        }
        async Task UpdatePreview(TabPage tab) {
            int version=++previewVersion;
            partVideo=null;partCount.Visible=false;partList.Items.Clear();partList.Visible=false;
            if(preview.CoreWebView2!=null)preview.CoreWebView2.Navigate("about:blank");
            ResetSpecs();
            if(!tab.Visible || worksTable.SelectedItems.Count==0) {
                previewTitle.Text="选择一条作品以预览";
                if(preview.CoreWebView2!=null)preview.CoreWebView2.Navigate("about:blank");
                return;
            }
            var item=worksTable.SelectedItems[0];
            previewTitle.Text=item.SubItems[1].Text+Environment.NewLine+item.SubItems[2].Text;
            try {
                if(item.Text=="视频"){
                    await Task.Delay(180);
                    if(version!=previewVersion)return;
                    var detail=await Api("/x/web-interface/view?bvid="+Uri.EscapeDataString(item.Name),CancellationToken.None);
                    if(version!=previewVersion || IsDisposed)return;
                    PopulateParts(item,Items(detail,"pages"));
                    return;
                }
                if(previewInit==null)previewInit=InitializePreview();
                await previewInit;
                if(version!=previewVersion || IsDisposed)return;
                preview.CoreWebView2.NavigateToString(PostPreview(item));
            } catch(Exception ex){if(previewInit!=null && previewInit.IsFaulted)previewInit=null;if(version==previewVersion&&!IsDisposed)previewTitle.Text="预览失败："+ex.Message;}
        }
        static string PostPreview(ListViewItem item) {
            var raw=item.Tag;
            var content=Field(raw,"modules","module_dynamic");
            var major=Field(content,"major");
            string body=Str(content,"desc","text");
            if(body=="")body=Str(major,"opus","summary","text");
            var html=new StringBuilder("<meta charset='utf-8'><style>body{font:16px/1.65 'Microsoft YaHei UI';margin:16px;color:#222}p{white-space:pre-wrap;overflow-wrap:anywhere}img{max-width:100%;display:block;margin:10px 0}</style>");
            html.Append("<p>").Append(WebUtility.HtmlEncode(body==""?item.SubItems[1].Text:body)).Append("</p>");
            var images=Field(major,"opus","pics") as object[]??Field(major,"draw","items") as object[]??new object[0];
            foreach(var pic in images){
                string url=Str(pic,"url");if(url=="")url=Str(pic,"src");
                Uri uri;if(Uri.TryCreate(url.StartsWith("//")?"https:"+url:url,UriKind.Absolute,out uri)&&uri.Host.EndsWith(".hdslb.com",StringComparison.OrdinalIgnoreCase))
                    html.Append("<img src=\"").Append(WebUtility.HtmlEncode(new UriBuilder(uri){Scheme="https",Port=-1}.Uri.AbsoluteUri)).Append("\">");
            }
            return html.Append("<p><a href='https://t.bilibili.com/").Append(Uri.EscapeDataString(item.Name)).Append("'>查看完整动态</a></p>").ToString();
        }
    }
}
