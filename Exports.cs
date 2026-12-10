using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BilidownPlus {
    partial class MainWindow {
        const int WithAudio=1, Cover=2, Subtitles=4, AudioOnly=8, VideoOnly=16;
        const int AnyMedia=WithAudio|AudioOnly|VideoOnly;
        int selectedExports=WithAudio|Cover|Subtitles;
        void SetupExportMenu(FlowLayoutPanel row) {
            var button=new Button {Text="导出选项 (3) ▾",AutoSize=true};
            var menu=new ContextMenuStrip();
            string[] labels={"视频（含音频）","封面","字幕","音频","视频（无音频）"};
            for(int i=0;i<labels.Length;i++){
                int flag=1<<i;
                var item=new ToolStripMenuItem(labels[i]) {Checked=(selectedExports&flag)!=0};
                item.Click+=delegate {
                    int next=selectedExports^flag;
                    if(next==0){progress.Text="请至少保留一种导出内容";return;}
                    selectedExports=next;UpdateSettingsSummary();item.Checked=(next&flag)!=0;
                    button.Text="导出选项 ("+menu.Items.Cast<ToolStripMenuItem>().Count(x=>x.Checked)+") ▾";
                };
                menu.Items.Add(item);
            }
            button.Click+=delegate {menu.Show(button,0,button.Height);};
            button.Disposed+=delegate {menu.Dispose();};
            row.Controls.Add(button);
        }
        static Uri AssetUrl(string value) {
            Uri uri;
            if(value.StartsWith("//"))value="https:"+value;
            if(!Uri.TryCreate(value,UriKind.Absolute,out uri)||(uri.Scheme!="https"&&uri.Scheme!="http"))
                throw new InvalidDataException("未取得有效的资源地址");
            return new UriBuilder(uri){Scheme="https",Port=-1}.Uri;
        }
        static async Task<byte[]> ReadAsset(string url) {
            using(var request=new HttpRequestMessage(HttpMethod.Get,AssetUrl(url))){
                request.Headers.Referrer=new Uri("https://www.bilibili.com/");
                request.Headers.UserAgent.ParseAdd("Mozilla/5.0");
                using(var response=await media.SendAsync(request)){
                    response.EnsureSuccessStatusCode();
                    return await response.Content.ReadAsByteArrayAsync();
                }
            }
        }
        static async Task ExportCover(string dir,string frame,string cover,string stem=null) {
            string output=Path.Combine(dir,(stem??"封面")+".jpg");
            if(File.Exists(output)&&new FileInfo(output).Length>0)return;
            var bytes=await ReadAsset(cover==""?frame:cover);
            string cache=Path.Combine(dir,".tracks");Directory.CreateDirectory(cache);
            string source=Path.Combine(cache,"cover.input"), jpg=Path.Combine(cache,"cover.jpg");
            await Task.Run(delegate {
                File.WriteAllBytes(source,bytes);
                try {Ffmpeg("-y -i "+Q(source)+" -frames:v 1 -c:v mjpeg -q:v 2 "+Q(jpg)); Publish(jpg,output);}
                finally {File.Delete(source);}
            });
        }
        static string Stamp(double value) {
            if(double.IsNaN(value)||double.IsInfinity(value)||value<0)throw new InvalidDataException("字幕时间无效");
            var t=TimeSpan.FromMilliseconds(Math.Round(value*1000,MidpointRounding.AwayFromZero));
            return string.Format(CultureInfo.InvariantCulture,"{0:00}:{1:00}:{2:00},{3:000}",(long)t.TotalHours,t.Minutes,t.Seconds,t.Milliseconds);
        }
        static string ToSrt(object json) {
            var text=new StringBuilder();int index=0;
            foreach(var cue in Items(json,"body")){
                string content=Str(cue,"content"); if(string.IsNullOrWhiteSpace(content))continue;
                double start=double.Parse(Str(cue,"from"),CultureInfo.InvariantCulture);
                double end=double.Parse(Str(cue,"to"),CultureInfo.InvariantCulture);
                if(end<start)throw new InvalidDataException("字幕结束时间早于开始时间");
                text.AppendLine((++index).ToString()).AppendLine(Stamp(start)+" --> "+Stamp(end)).AppendLine(content).AppendLine();
            }
            if(index==0)throw new InvalidDataException("字幕轨为空");
            return text.ToString();
        }
        async Task<bool> ExportSubtitles(string dir,string bv,long cid,string fileStem=null) {
            string key=Mixin(await Api("/x/web-interface/nav",CancellationToken.None,true));
            var player=await Api("/x/player/wbi/v2?"+Signed("bvid="+bv+"&cid="+cid,key),CancellationToken.None);
            var sub=Field(player,"subtitle");
            var tracks=Items(sub,"subtitles");
            if(tracks.Length==0){
                if(Equals(Field(sub,"need_login_subtitle"),true))throw new LoginNeeded();
                return false;
            }
            var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var track in tracks){
                string lang=Regex.Replace(Str(track,"lan"),"[^a-zA-Z0-9_-]","_");
                string stem=(fileStem??"视频")+(tracks.Length==1?"":"."+(lang==""?"und":lang));
                string name=stem;
                for(int i=2;!used.Add(name);i++)name=stem+"-"+i;
                string path=Path.Combine(dir,name+".srt");
                if(File.Exists(path)&&new FileInfo(path).Length>0)continue;
                string url=Str(track,"subtitle_url");
                if(url.Length==0 && Equals(Field(sub,"need_login_subtitle"),true))throw new LoginNeeded();
                var json=Json().DeserializeObject(Encoding.UTF8.GetString(await ReadAsset(url)).TrimStart('\uFEFF'));
                AtomicText(path,ToSrt(json));
            }
            return true;
        }
        static void Publish(string source,string output) {
            if(File.Exists(output)) File.Replace(source,output,null); else File.Move(source,output);
        }
        async Task ExportStreams(Job job,string dir,string scratch,string bv,int seconds,object video,object audio,string partStem=null) {
            string stem=partStem??job.BaseName??"视频";
            string full=Path.Combine(dir,stem+".mp4"),silent=Path.Combine(dir,stem+"（无音频）.mp4");
            string format=Str(audio,"codecs").ToLowerInvariant();
            string audioPath=Path.Combine(dir,(partStem??job.BaseName??"音频")+(format.Contains("flac")?".flac":format.Contains("opus")?".mka":".m4a"));
            bool fullJob=(job.Exports&WithAudio)!=0,silentJob=(job.Exports&VideoOnly)!=0,audioJob=(job.Exports&AudioOnly)!=0&&audio!=null;
            if(fullJob && File.Exists(full)){
                if(!await Task.Run(()=>Verified(full,seconds,audio!=null)))throw new IOException("已有视频校验失败");
                fullJob=false;
            }
            if(silentJob && File.Exists(silent))silentJob=!await Task.Run(()=>Verified(silent,seconds,false));
            if(audioJob && File.Exists(audioPath))audioJob=!await Task.Run(()=>VerifyTrack(audioPath,seconds,"a"));
            if(!fullJob&&!silentJob&&!audioJob)return;
            string v=fullJob||silentJob?await GetTrack(video,scratch,"视频",bv,job):null;
            string a=(fullJob||audioJob)&&audio!=null?await GetTrack(audio,scratch,"音频",bv,job):null;
            SetStatus(job,"导出并校验");
            await Task.Run(delegate {
                string tmp=Path.Combine(scratch,"成品.mp4");
                if(fullJob){Mux(v,a,tmp,seconds);Publish(tmp,full);}
                if(silentJob){Mux(v,null,tmp,seconds);Publish(tmp,silent);}
                if(audioJob){
                    tmp=Path.Combine(scratch,Path.GetFileName(audioPath));
                    Ffmpeg("-y -i "+Q(a)+" -map 0:a:0 -c copy -strict -2 "+Q(tmp));
                    if(!VerifyTrack(tmp,seconds,"a"))throw new IOException("音频时长校验失败");
                    Publish(tmp,audioPath);
                }
                if(v!=null)File.Delete(v);if(a!=null)File.Delete(a);
            });
        }
    }
}
