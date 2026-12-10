using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BilidownPlus {
    partial class MainWindow {
        readonly Dictionary<string,ListViewItem> catalog=new Dictionary<string,ListViewItem>();
        readonly ListView downloads=Table("标题","类型","进度","状态");
        readonly ComboBox filter=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList, Width=140 };
        readonly Queue<Job> waiting=new Queue<Job>();
        readonly Dictionary<string,Job> jobs=new Dictionary<string,Job>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<int,string> autoRoots=new Dictionary<int,string>();
        string scanUid;
        int autoTypes;
        bool busy;
        class Job {
            public string[] Parts;
            public string Status;
            public bool TitleDirectory;
            public int Cap; public int Exports=1; public string ExportNote;
            public string Sound,Codec,BaseName,Rule,UpName,UpUid,QualityLabel,AddedDate; public int Sequence;
            public ListViewItem Source, Row;
            public string Dir;
            public Dictionary<string,long> Files;
            public bool Retry;
        }
        int FilterMask { get { return filter.SelectedIndex==0?3:filter.SelectedIndex; } }
        static bool Matches(ListViewItem item,int mask) { return (mask & (item.Text=="视频"?1:2))!=0; }
        void SetupDownloads(TabPage tab) {
            worksTable.CheckBoxes=true; worksTable.ItemChecked+=delegate { ScheduleCount(); };
            var bar=new FlowLayoutPanel { Dock=DockStyle.Top, Height=38 };
            tab.Controls.Add(bar);
            filter.Items.AddRange(new object[]{"视频＋图文","仅视频","仅图文"});
            filter.SelectedIndex=0; bar.Controls.Add(filter);
            filter.SelectedIndexChanged+=delegate {
                worksTable.BeginUpdate();
                try {
                    worksTable.Items.Clear();
                    worksTable.Items.AddRange(catalog.Values.Where(x=>Matches(x,FilterMask)).ToArray());
                } finally { worksTable.EndUpdate(); ScheduleCount(); }
            };
            foreach(bool all in new[]{false,true}) {
                var button=new Button { Text=all?"下载全部":"下载选中",AutoSize=true };
                bar.Controls.Add(button);
                if(!all) { selectedButton=button;  ScheduleCount(); }
                button.Click+=delegate {
                    if(string.IsNullOrEmpty(scanUid)) {progress.Text="请先获取作品"; return;}
                    if(all && running!=null) {
                        autoTypes |= FilterMask;
                        foreach(int bit in new[]{1,2}) if((FilterMask & bit)!=0) autoRoots[bit]=folder.Text;
                        SaveScanIntent();
                    }
                    var selected=catalog.Values.Where(x=>Matches(x,FilterMask)&&(all||x.Checked)).ToArray();
                    foreach(var item in selected) Enqueue(item,folder.Text);
                    if(selected.Length==0 && !all) progress.Text="请先勾选作品";
                };
            }
        }
        const string OwnerFile=".bilidown-video";
        string VideoDirectory(string parent,ListViewItem item) {
            string title=SafeName(item.SubItems[1].Text,76,"未命名视频");
            for(int n=1;;n++) {
                string dir=Path.Combine(parent,n==1?title:title+" ("+n+")");
                Job existing;
                if(jobs.TryGetValue(dir,out existing)){
                    if(existing.TitleDirectory && existing.Source.Name==item.Name)return dir;
                    continue;
                }
                if(File.Exists(dir))continue;
                if(!Directory.Exists(dir))return dir;
                string marker=Path.Combine(dir,OwnerFile);
                if(File.Exists(marker) && File.ReadAllText(marker)==item.Name)return dir;
            }
        }
        static void ClaimVideoDirectory(Job job) {
            Directory.CreateDirectory(job.Dir);
            string marker=Path.Combine(job.Dir,OwnerFile);
            if(!File.Exists(marker) && !Directory.EnumerateFileSystemEntries(job.Dir).Any()){
                using(var file=new FileStream(marker,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var writer=new StreamWriter(file))writer.Write(job.Source.Name);
                File.SetAttributes(marker,File.GetAttributes(marker)|FileAttributes.Hidden);
            }
            if(!File.Exists(marker) || File.ReadAllText(marker)!=job.Source.Name)
                throw new IOException("目标文件夹已被占用，请重新添加下载任务");
        }
        void Enqueue(ListViewItem item,string root) {
            bool video=item.Text=="视频";
            string[] parts=video?SelectedParts(item.Name):null;
            if(parts!=null && parts.Length==0){progress.Text="已跳过未勾选分 P 的视频";return;}
            if(!video && !Regex.IsMatch(item.Name,@"\A[0-9]+\z")) return;
            string oldDir=Path.Combine(root,scanUid,video?"视频":"动态",item.Name);
            bool legacy=!video && (jobs.ContainsKey(oldDir)||Directory.Exists(oldDir));
            string dir;
            try {
                dir=video?VideoDirectory(Path.Combine(root,AuthorFolder(item),"视频"),item):
                    legacy?oldDir:Path.Combine(root,AuthorFolder(item),"图文",item.Name);
            } catch(Exception ex){progress.Text="无法选择保存目录："+ex.Message;return;}
            Job job;
            if(jobs.TryGetValue(dir,out job)) {
                string status=job.Status;
                if(!status.StartsWith("失败") && !(status.StartsWith("已归档") && (!Intact(job) || (video && ((job.Exports & selectedExports)!=selectedExports || !CoversParts(job.Parts,parts)))))) return;
                job.Retry=status.StartsWith("失败");
            } else {
                var row=new ListViewItem(new[]{item.SubItems[1].Text,item.Text,"",""});
                downloads.Items.Add(row);
                job=new Job { TitleDirectory=video, Source=item, Row=row, Dir=dir, BaseName=legacy?null:FileStem(item) }; if(!legacy && namingRule!=null) CaptureNaming(job); jobs.Add(dir,job);
            }
            SetStatus(job,"排队中");
            job.Parts=parts;
            job.Exports=video?selectedExports:1; job.ExportNote=null;
            job.Cap=QualityCap();
            job.Sound=(string)sound.SelectedItem; job.Codec=(string)codec.SelectedItem;
            SaveJob(job); waiting.Enqueue(job); Drain();
        }
        async void Drain() {
            if(busy) return;
            busy=true;
            try {
                while(waiting.Count>0 && !IsDisposed) {
                    var job=waiting.Dequeue();
                    try {
                        SetStatus(job,"正在归档");
                        if(job.Source.Text=="视频") await DownloadVideo(job);
                        else await Archive(job);
                        job.Files=Inventory(job);
                        SetStatus(job,"已归档"+job.ExportNote);
                    } catch(LoginNeeded) { SetStatus(job,"等待重新登录"); }
                    catch(Exception ex) { SetStatus(job,"失败："+ex.Message); }
                    SaveJob(job);
                }
            } catch(Exception ex) {progress.Text="保存队列失败："+ex.Message;} finally { busy=false; }
        }
        class Block { public string Text,Image; }
        static string NodeText(object paragraph) {
            var words=new StringBuilder();
            foreach(var n in Items(paragraph,"nodes")) {
                string word=Str(n,"word","words");
                if(word=="") word=Str(n,"rich","text");
                if(word=="") word=Str(n,"formula","latex_content");
                if(word=="" && Field(n,"word")==null) throw new InvalidDataException("未识别的正文节点");
                words.Append(word);
            }
            return words.ToString();
        }
        static void Paragraphs(List<Block> blocks,object detail) {
            foreach(var module in Items(detail,"item","modules")) {
                if(Field(module,"module_content")==null) continue;
                foreach(var p in Items(module,"module_content","paragraphs")) {
                    switch(Str(p,"para_type")) {
                        case "1": case "4":
                            blocks.Add(new Block {Text=NodeText(Field(p,"text"))}); break;
                        case "2":
                            foreach(var pic in Items(Field(p,"pic")??Field(p,"pics"),"pics"))
                                blocks.Add(new Block {Image=Str(pic,"url")});
                            break;
                        case "3": blocks.Add(new Block {Text="——"}); break;
                        case "5":
                            foreach(var line in Items(p,"list","items"))
                                blocks.Add(new Block {Text="- "+NodeText(line)});
                            break;
                        case "6":
                            var card=Field(p,"link_card","card");
                            var kind=Str(card,"type").Replace("LINK_CARD_TYPE_","").ToLowerInvariant();
                            string label=Str(card,kind,"title")+" "+Str(card,kind,"text")+" "+Str(card,kind,"jump_url");
                            if(label.Trim()=="") throw new InvalidDataException("未识别的链接卡片");
                            blocks.Add(new Block {Text=label.Trim()}); break;
                        case "7": blocks.Add(new Block {Text=Str(p,"code","content")}); break;
                        default: throw new InvalidDataException("暂未支持的正文段落 "+Str(p,"para_type"));
                    }
                }
            }
        }
        static string CachedPlainPost(object raw,object opus) {
            string type=Str(raw,"type");
            if(type!="DYNAMIC_TYPE_DRAW" && type!="DYNAMIC_TYPE_WORD") return "";
            if(Field(opus,"paywall")!=null || Equals(Field(raw,"basic","is_only_fans"),true) ||
               Str(opus,"style")!="0") return "";
            var pics=Field(opus,"pics") as object[];
            var nodes=Field(opus,"summary","rich_text_nodes") as object[];
            string text=Str(opus,"summary","text");
            if(pics==null || pics.Length>=9 || pics.Any(p=>Str(p,"url")=="") || nodes==null || nodes.Length==0 ||
               text.Length==0 || text.Length>=500 || text.TrimEnd().EndsWith("…") || text.TrimEnd().EndsWith("...")) return "";
            if(nodes.Any(n=>Str(n,"type")!="RICH_TEXT_NODE_TYPE_TEXT")) return "";
            return string.Concat(nodes.Select(n=>Str(n,"orig_text")))==text?text:"";
        }
        async Task Archive(Job job) {
            var item=job.Source; var raw=item.Tag;
            var major=Field(raw,"modules","module_dynamic","major");
            var blocks=new List<Block>();
            string heading=Str(major,"opus","title");
            string cached=CachedPlainPost(raw,Field(major,"opus"));
            if(cached!="") { blocks.Add(new Block {Text=cached}); foreach(var p in Items(major,"opus","pics"))blocks.Add(new Block {Image=Str(p,"url")}); job.ExportNote=" · 列表正文"; }
            else if(Field(major,"opus")!=null) {
                var detail=await Api("/x/polymer/web-dynamic/v1/opus/detail?features=htmlNewStyle&id="+item.Name,CancellationToken.None);
                Paragraphs(blocks,detail);
            } else {
                string desc=Str(raw,"modules","module_dynamic","desc","text");
                if(desc!="") blocks.Add(new Block {Text=desc});
                if(Field(major,"draw")!=null)
                    foreach(var image in Items(major,"draw","items")) blocks.Add(new Block {Image=Str(image,"src")});
                string bv=Str(major,"archive","bvid");
                if(bv!="") blocks.Add(new Block {Text="关联视频 https://www.bilibili.com/video/"+bv});
            }
            if(Field(raw,"orig")!=null)
                blocks.Add(new Block {Text="转发自 "+Str(raw,"orig","modules","module_author","name")+" https://t.bilibili.com/"+Str(raw,"orig","id_str")});
            if(blocks.Count==0) throw new InvalidDataException("未取得可归档正文");
            int total=blocks.Count(b=>b.Image!=null);
            var report=new Progress<int>(n=>job.Row.SubItems[2].Text=n+"/"+total+" 张");
            string metadata=Str(raw,"modules","module_author","name")+"  "+item.SubItems[2].Text;
            string original="https://t.bilibili.com/"+item.Name;
            await Task.Run(()=>WriteArchive(job.Dir,heading,metadata,original,blocks,report,job.BaseName));
        }
        static void WriteArchive(string dir,string heading,string metadata,string original,List<Block> blocks,IProgress<int> progress,string stem=null) {
            Directory.CreateDirectory(dir);
            string body=Path.Combine(dir,(stem??"正文")+".md");
            string manifest=Path.Combine(dir,"图片记录.json");
            var saved=File.Exists(manifest)?Json().Deserialize<Dictionary<string,ImageRecord>>(File.ReadAllText(manifest)):new Dictionary<string,ImageRecord>();
            var existing=new Dictionary<int,string>();
            if(File.Exists(body) && !File.Exists(manifest)) {
                foreach(Match m in Regex.Matches(File.ReadAllText(body),@"(?m)^!\[图片 (\d+)\]\((\d+\.(?:jpg|png|webp|avif|gif))\)"))
                    existing[int.Parse(m.Groups[1].Value)]=m.Groups[2].Value;
            }
                var md=new StringBuilder();
                if(heading!="") md.AppendLine("# "+WebUtility.HtmlEncode(heading)).AppendLine();
                md.AppendLine(WebUtility.HtmlEncode(metadata)).AppendLine().AppendLine("[原帖]("+original+")").AppendLine();
                int count=0;
                foreach(var block in blocks) {
                    if(block.Image==null) md.AppendLine(WebUtility.HtmlEncode(block.Text));
                    else {
                        string key=(++count).ToString();
                        ImageRecord image; string name;
                        string hash=Hash(block.Image);
                        if(saved.TryGetValue(key,out image) && image.Hash==hash && image.Size>0 &&
                            File.Exists(Path.Combine(dir,image.Name)) && new FileInfo(Path.Combine(dir,image.Name)).Length==image.Size)
                            name=image.Name;
                        else {
                            if(!existing.TryGetValue(count,out name) || !File.Exists(Path.Combine(dir,name)) || new FileInfo(Path.Combine(dir,name)).Length==0)
                                try {name=SaveImage(dir,count,block.Image);} catch(Exception ex){throw new IOException("第 "+count+" 张图片："+ex.Message,ex);}
                            saved[key]=new ImageRecord {Name=name,Hash=hash,Size=new FileInfo(Path.Combine(dir,name)).Length};
                            AtomicText(manifest,Json().Serialize(saved));
                        }
                        md.AppendLine("![图片 "+count+"]("+name+")"); progress.Report(count);
                    }
                    md.AppendLine();
                }
                AtomicText(body,md.ToString());
        }
        public class ImageRecord { public string Name,Hash; public long Size; }
        static string SaveImage(string dir,int index,string address) {
            Uri uri;
            if(!Uri.TryCreate(address.StartsWith("//")?"https:"+address:address,UriKind.Absolute,out uri)
                || (uri.Scheme!="http"&&uri.Scheme!="https") || !uri.Host.EndsWith(".hdslb.com",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("无效的图片来源");
            var req=(HttpWebRequest)WebRequest.Create(new UriBuilder(uri){Scheme="https",Port=-1}.Uri);
            req.AllowAutoRedirect=false; req.Timeout=20000; req.ReadWriteTimeout=20000;
            req.Referer="https://www.bilibili.com/";
            using(var res=OpenStage(req,"图片 "+uri.Host))
            using(var stream=res.GetResponseStream()) {
                string ext;
                switch(res.ContentType.Split(';')[0].Trim().ToLowerInvariant()) {
                    case "image/jpeg": ext=".jpg";break;
                    case "image/png": ext=".png";break;
                    case "image/webp": ext=".webp";break;
                    case "image/gif": ext=".gif";break;
                    case "image/avif": ext=".avif";break;
                    default: throw new InvalidDataException("图片格式无法识别");
                }
                string name=index.ToString("D3")+ext;
                string dest=Path.Combine(dir,name), tmp=dest+".partial";
                using(var file=File.Create(tmp)) {
                    stream.CopyTo(file);
                    if(file.Length==0 || (res.ContentLength>=0 && file.Length!=res.ContentLength))
                        throw new InvalidDataException("图片下载不完整");
                }
                if(File.Exists(dest)) File.Replace(tmp,dest,null); else File.Move(tmp,dest);
                return name;
            }
        }
    }
}
