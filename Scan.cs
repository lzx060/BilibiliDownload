using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace BilidownPlus {
    partial class MainWindow {
        readonly ListView worksTable = Table("类型","标题","发布时间","状态");
        sealed class PublicationOrder : System.Collections.IComparer {
            public bool NewestFirst=true;
            static long Timestamp(ListViewItem item) {
                var cell=item.SubItems[2];
                if(cell.Tag is long) return (long)cell.Tag;
                long seconds;
                if(!long.TryParse(Str(item.Tag,"created"),out seconds) &&
                   !long.TryParse(Str(item.Tag,"modules","module_author","pub_ts"),out seconds)) {
                    DateTime local;
                    seconds=DateTime.TryParseExact(cell.Text,new[]{"yyyy-MM-dd HH:mm:ss","yyyy-MM-dd HH:mm"},CultureInfo.InvariantCulture,DateTimeStyles.AssumeLocal,out local)
                        ? (long)(local.ToUniversalTime()-Epoch).TotalSeconds : long.MinValue;
                }
                cell.Tag=seconds;
                return seconds;
            }
            public int Compare(object left,object right) {
                var a=(ListViewItem)left; var b=(ListViewItem)right;
                long x=Timestamp(a),y=Timestamp(b);
                if(x==y) return string.CompareOrdinal(a.Name,b.Name);
                if(x==long.MinValue) return 1;
                if(y==long.MinValue) return -1;
                return NewestFirst?y.CompareTo(x):x.CompareTo(y);
            }
        }
        readonly Button scan = new Button { Text="获取作品", AutoSize=true };
        readonly Label progress = Caption("");
        CancellationTokenSource running;
        static readonly DateTime Epoch = new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
        static object Field(object source, params string[] path) {
            foreach(string key in path) {
                var map = source as Map;
                if(map == null || !map.TryGetValue(key,out source)) return null;
            }
            return source;
        }
        static string Str(object source, params string[] path) { return Convert.ToString(Field(source,path),CultureInfo.InvariantCulture); }
        static object[] Items(object source, params string[] path) {
            var items = Field(source,path) as object[];
            if(items == null) throw new InvalidDataException("接口缺少列表字段");
            return items;
        }
        async Task<Map> Api(string path,CancellationToken token,bool allowGuest=false) {
            token.ThrowIfCancellationRequested();
            string url="https://api.bilibili.com"+path;
            string cookie="";
            if(ready) {
                var cookies=await browser.CoreWebView2.CookieManager.GetCookiesAsync(url);
                cookie=string.Join("; ",cookies.Select(c=>c.Name+"="+c.Value));
            }
            return await Task.Run(delegate {
                var req=(HttpWebRequest)WebRequest.Create(url);
                req.Timeout=20000; req.ReadWriteTimeout=20000; req.AllowAutoRedirect=false;
                req.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
                req.UserAgent="Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/131.0.0.0 Safari/537.36";
                req.Referer="https://space.bilibili.com/";
                if(cookie.Length>0) req.Headers[HttpRequestHeader.Cookie]=cookie;
                using(token.Register(req.Abort))
                using(var response=OpenStage(req,new Uri(url).AbsolutePath))
                using(var reader=new StreamReader(response.GetResponseStream())) {
                    var json=new JavaScriptSerializer { MaxJsonLength=16000000 }.DeserializeObject(reader.ReadToEnd());
                    string code=Str(json,"code");
                    if(code=="-101" && !allowGuest) throw new LoginNeeded();
                    if(code=="-10403" || code=="-403") throw new InvalidDataException("账号权益不足或平台限制访问（"+code+"）");
                    if(code!="0" && !(allowGuest && code=="-101"))
                        throw new InvalidDataException("B 站 "+code+" "+Str(json,"message"));
                    var data=Field(json,"data") as Map;
                    if(data==null) throw new InvalidDataException("接口缺少 data");
                    return data;
                }
            },token);
        }
        static string ImageKey(object data,string name) {
            var uri=new Uri(Str(data,"wbi_img",name));
            return Path.GetFileNameWithoutExtension(uri.AbsolutePath);
        }
        static string Mixin(object data) {
            string keys=ImageKey(data,"img_url")+ImageKey(data,"sub_url");
            int[] order={46,47,18,2,53,8,23,32,15,50,10,31,58,3,45,35,27,43,5,49,33,9,42,19,29,28,14,39,12,38,41,13,37,48,7,16,24,55,40,61,26,17,0,1,60,51,30,4,22,25,54,21,56,59,6,63,57,62,11,36,20,34,44,52};
            return new string(order.Where(i=>i<keys.Length).Take(32).Select(i=>keys[i]).ToArray());
        }
        static string Signed(string parameters,string key) {
            string query=string.Join("&",(parameters+"&wts="+(long)(DateTime.UtcNow-Epoch).TotalSeconds).Split('&').OrderBy(p=>p,StringComparer.Ordinal));
            using(var md5=MD5.Create()) return query+"&w_rid="+BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(query+key))).Replace("-","").ToLowerInvariant();
        }
        void SetupScan(FlowLayoutPanel row) {
            var order=new PublicationOrder();
            worksTable.ListViewItemSorter=order;
            worksTable.Columns[2].Text="发布时间 ↓";
            worksTable.Columns[2].Width=170;
            worksTable.ColumnClick+=delegate(object sender,ColumnClickEventArgs e) {
                if(e.Column!=2) return;
                order.NewestFirst=!order.NewestFirst;
                worksTable.Columns[2].Text=order.NewestFirst?"发布时间 ↓":"发布时间 ↑";
                worksTable.Sort();
            };
            uid.Width=155; row.Controls.Add(scan); 
            scan.Click+=async delegate { await StartScan(); };
            worksTable.DoubleClick+=delegate { if(partList.Visible)partList.Focus(); };
            FormClosing+=delegate { if(running!=null) running.Cancel(); };
        }
        async Task StartScan() {
            if(running!=null) { running.Cancel(); return; }
            long number;
            if(!long.TryParse(uid.Text.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out number)||number<=0) {
                progress.Text="请输入有效的数字 UID"; return;
            }
            string mid=number.ToString(CultureInfo.InvariantCulture);
            running=new CancellationTokenSource(); var token=running.Token;
            uid.Enabled=false; scan.Text="停止扫描"; worksTable.Items.Clear(); catalog.Clear(); ScheduleCount(); scanUid=mid; autoTypes=0;
            var errors=new List<string>();
            try {
                AtomicText(Path.Combine(state,"last-uid.txt"),mid);
                if(File.Exists(ScanFile("active"))) {
                    var saved=Json().Deserialize<ScanIntent>(File.ReadAllText(ScanFile("active")));
                    autoTypes=saved.Types; autoRoots[1]=saved.Videos; autoRoots[2]=saved.Posts;
                }
                SaveScanIntent(); LoadCatalog();
                foreach(var job in jobs.Values.Where(j=>j.Status.StartsWith("已归档") && !Intact(j))) {
                    SetStatus(job,"排队中"); SaveJob(job); waiting.Enqueue(job);
                }
                Drain();
                foreach(var item in catalog.Values.Where(i=>Matches(i,autoTypes))) Enqueue(item,autoRoots[item.Text=="视频"?1:2]);
                foreach(string feed in new[]{"投稿","动态"}) {
                    try {
                        if(feed=="投稿") await Videos(mid,token); else await Dynamics(mid,token);
                    } catch(Exception ex) {
                        token.ThrowIfCancellationRequested(); errors.Add(feed+"："+ex.Message);
                    }
                }
                progress.Text=(errors.Count==0?"扫描完成":"扫描未完成")+" · "+catalog.Count+" 条";
                if(errors.Count==0) File.Delete(ScanFile("active"));
                if(errors.Count>0) MessageBox.Show(this,string.Join(Environment.NewLine,errors),"扫描未完成");
            } catch(OperationCanceledException) { if(!IsDisposed && !Disposing) progress.Text="已停止，保留已扫描作品"; }
            catch(Exception ex) {progress.Text="扫描失败："+ex.Message;}
            finally {
                running.Dispose(); running=null;
                if(!IsDisposed) { uid.Enabled=true; scan.Text="获取作品"; }
            }
        }
        void AddWork(string id,string type,string title,string stamp,string detail,object raw) {
            if(string.IsNullOrEmpty(id)) throw new InvalidDataException("作品缺少标识");
            if(catalog.ContainsKey(id)) return;
            long ts; string date=long.TryParse(stamp,out ts)?Epoch.AddSeconds(ts).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture):"";
            var item=new ListViewItem(new[]{type,title,date,detail}) {Name=id,Tag=raw};
            AtomicText(ScanFile("works/"+Hash(id)),Json().Serialize(new SavedWork(item)));
            catalog.Add(id,item);
            if(Matches(item,FilterMask)) worksTable.Items.Add(item); ScheduleCount();
            if(Matches(item,autoTypes)) Enqueue(item,autoRoots[item.Text=="视频"?1:2]);
        }
        async Task Videos(string mid,CancellationToken token) {
            progress.Text="正在获取投稿";
            string key=Mixin(await Api("/x/web-interface/nav",token,true));
            var seen=new HashSet<string>();
            var point=Checkpoint("videos");
            int start=point.Cursor==null?1:Math.Max(1,int.Parse(point.Cursor)-1);
            for(int page=start;;page++) {
                progress.Text="投稿 · 第 "+page+" 页";
                string query="mid="+mid+"&order=pubdate&pn="+page+"&ps=30";
                var data=await Api("/x/space/wbi/arc/search?"+Signed(query,key),token);
                var items=Items(data,"list","vlist");
                int before=seen.Count;
                foreach(var v in items) {
                    if(!seen.Add(Str(v,"bvid"))) continue;
                    string parts=Str(v,"videos");
                    AddWork(Str(v,"bvid"),"视频",Str(v,"title"),Str(v,"created"),parts==""?"双击查看分 P":parts+" P",v);
                }
                int total;
                if(!int.TryParse(Str(data,"page","count"),out total)) throw new InvalidDataException("缺少投稿总数");
                if(CommitPage("videos",point,items.Select(v=>Str(v,"bvid")).ToArray(),(page+1).ToString(),(page-1)*30+items.Length>=total)) return;
                if(before==seen.Count) throw new InvalidDataException("投稿分页未推进");
                await Task.Delay(650,token);
            }
        }
        async Task Dynamics(string mid,CancellationToken token) {
            var point=Checkpoint("posts");
            string offset=point.Cursor??""; var offsets=new HashSet<string>();
            for(int page=1;;page++) {
                progress.Text="动态 · 第 "+page+" 页";
                var data=await Api("/x/polymer/web-dynamic/v1/feed/space?features=itemOpusStyle&host_mid="+mid+"&offset="+Uri.EscapeDataString(offset),token);
                foreach(var entry in Items(data,"items")) {
                    var content=Field(entry,"modules","module_dynamic");
                    var major=Field(content,"major");
                    var video=Field(major,"archive");
                    string text=Str(content,"desc","text");
                    string stamp=Str(entry,"modules","module_author","pub_ts");
                    string bv=Str(video,"bvid");
                    if(bv!="") {
                        var archive=video as Map; if(archive!=null)archive["author"]=Str(entry,"modules","module_author","name");
                        AddWork(bv,"视频",Str(video,"title"),stamp,"双击查看分 P",video);
                        if(text.Length==0) continue;
                    }
                    string title=new[]{text,Str(major,"opus","title"),Str(major,"opus","summary","text"),Str(major,"article","title")}.FirstOrDefault(s=>s.Length>0);
                    string id=Str(entry,"id_str");
                    AddWork(id,Str(entry,"type")=="DYNAMIC_TYPE_FORWARD"?"转发":"动态",title??("动态 "+id),stamp,bv==""?"已发现":"关联 "+bv,entry);
                }
                object more=Field(data,"has_more");
                if(!(more is bool)) throw new InvalidDataException("缺少动态分页状态");
                offset=Str(data,"offset");
                if((bool)more && (offset=="" || !offsets.Add(offset))) throw new InvalidDataException("动态分页未推进");
                if(CommitPage("posts",point,Items(data,"items").Select(v=>Str(v,"id_str")).ToArray(),offset,!(bool)more)) return;
                await Task.Delay(650,token);
            }
        }
    }
}
