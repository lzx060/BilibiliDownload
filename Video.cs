using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace BilidownPlus {
    partial class MainWindow {
        class LoginNeeded:Exception {}
        readonly ComboBox quality=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Width=105};
        readonly ComboBox sound=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Width=130};
        readonly ComboBox codec=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Width=90};
        static void AddOptions(FlowLayoutPanel row,string label,ComboBox box,params string[] values) {
            row.Controls.Add(Caption(label)); box.Items.AddRange(values); box.SelectedIndex=0; row.Controls.Add(box);
        }
        static string CodecName(object track) {
            string value=Str(track,"codecs").ToLowerInvariant();
            if(value.StartsWith("avc"))return "AVC";
            if(value.StartsWith("av01"))return "AV1";
            if(value.StartsWith("hev")||value.StartsWith("hvc"))return "HEVC";
            return "";
        }
        static object VideoTrack(object dash,int cap,string choice) {
            var selected=Items(dash,"video").Where(x=>Number(x,"id")<=cap && MediaUrl(x)!="" &&
                (choice=="自动"||CodecName(x)==choice)).OrderByDescending(x=>Number(x,"id"))
                .ThenByDescending(x=>CodecName(x)=="AVC").FirstOrDefault();
            if(selected==null)throw new InvalidDataException("当前画质上限内未提供所选编码："+choice);
            return selected;
        }
        static object AudioTrack(object dash,string choice) {
            var normal=Field(dash,"audio") as object[]??new object[0];
            var dolby=Field(dash,"dolby","audio") as object[]??new object[0];
            var flac=Field(dash,"flac","audio");
            var all=normal.Concat(dolby).Concat(new[]{flac}).Where(x=>x!=null&&MediaUrl(x)!="");
            if(choice=="自动")return all.OrderByDescending(x=>Number(x,"bandwidth")).FirstOrDefault();
            int id=choice=="64k"?30216:choice=="132k"?30232:choice=="192k"?30280:choice=="杜比全景声"?30250:30251;
            var track=all.FirstOrDefault(x=>Number(x,"id")==id);
            if(track==null)throw new InvalidDataException("当前视频或账号未提供所选音质："+choice);
            return track;
        }
        static readonly HttpClient media=new HttpClient(new HttpClientHandler {UseCookies=false,SslProtocols=System.Security.Authentication.SslProtocols.Tls12}) { Timeout=TimeSpan.FromMinutes(2) };
        static int Number(object data,string name) {
            int value; return int.TryParse(Str(data,name),out value)?value:0;
        }
        static string MediaUrl(object track) {
            var url=Str(track,"baseUrl"); return url.Length>0?url:Str(track,"base_url");
        }
        async Task DownloadVideo(Job job) {
            string bv=job.Source.Name;
            if(!Regex.IsMatch(bv,@"\ABV[A-Za-z0-9]{10}\z")) throw new InvalidDataException("BV 号无效");
            int cap=job.Cap==0?127:job.Cap;
            var detail=await Api("/x/web-interface/view?bvid="+bv,CancellationToken.None);
            if(Str(detail,"bvid")!=bv) throw new InvalidDataException("视频标识不匹配");
            if((job.Exports & AnyMedia)!=0 && Str(detail,"rights","download")=="0") throw new InvalidDataException("平台标记该稿件不可下载");
            var pages=Items(detail,"pages");
            if(pages.Length==0) throw new InvalidDataException("未取得分 P");
            var selected=job.Parts==null?null:new HashSet<string>(job.Parts);
            if(selected!=null && (selected.Count==0 || selected.Except(pages.Select(p=>Str(p,"cid"))).Any()))
                throw new InvalidDataException("所选分 P 已变化，请重新选择");
            if(job.TitleDirectory)ClaimVideoDirectory(job);
            var errors=new List<string>(); int missingSubs=0; bool subtitlesNeedLogin=false;
            for(int index=0;index<pages.Length;index++) {
                var page=pages[index]; long cid;
                if(selected!=null && !selected.Contains(Str(page,"cid")))continue;
                int number=Number(page,"page"), seconds=Number(page,"duration");
                if(number!=index+1||seconds<=0||!long.TryParse(Str(page,"cid"),out cid)||cid<=0) throw new InvalidDataException("分 P 信息不完整");
                string dir=job.TitleDirectory?job.Dir:Path.Combine(job.Dir,"P"+number.ToString("D3")+"-"+cid);
                Directory.CreateDirectory(dir);
                string partStem=job.Rule==null?job.BaseName:RenderName(job,cid.ToString(),number,Str(page,"part"));

                if(job.TitleDirectory && pages.Length>1)partStem=SafeName(partStem,80,"视频")+" - P"+number;
                job.Row.SubItems[2].Text="P"+number+"/"+pages.Length;
                if((job.Exports & Cover)!=0) {
                    try {await ExportCover(dir,Str(page,"first_frame"),Str(detail,"pic"),job.TitleDirectory || job.Rule!=null?partStem:null);}
                    catch(Exception ex){errors.Add("P"+number+" 封面："+ex.Message);}
                }
                if((job.Exports & Subtitles)!=0) {
                    try {if(!await ExportSubtitles(dir,bv,cid,partStem))missingSubs++;}
                    catch(LoginNeeded){subtitlesNeedLogin=true;}
                    catch(Exception ex){errors.Add("P"+number+" 字幕："+ex.Message);}
                }
                if((job.Exports & AnyMedia)==0) continue;
                for(int attempt=0;;attempt++) {
                    SetStatus(job,"解析分 P");
                    var data=await Api("/x/player/playurl?bvid="+bv+"&cid="+cid+"&fnval=4048&fourk=1&qn="+cap,CancellationToken.None);
                    if(Number(data,"is_preview")==1||Str(data,"is_preview")=="True"||Json().Serialize(Field(data,"accept_description")).Contains("试看"))
                        throw new InvalidDataException("仅有试看权限");
                    if(Number(data,"is_drm")==1 || Str(data,"is_drm")=="True") throw new InvalidDataException("受保护的媒体");
                    var dash=Field(data,"dash");
                    if(dash==null) throw new InvalidDataException("未取得可下载的完整音视频轨，请检查账号权益");
                    var video=(job.Exports & (WithAudio|VideoOnly))!=0?VideoTrack(dash,cap,job.Codec??"自动"):null;
                    var audio=(job.Exports & (WithAudio|AudioOnly))!=0?AudioTrack(dash,job.Sound??"自动"):null;
                    if((job.Exports & AudioOnly)!=0 && audio==null) errors.Add("P"+number+" 无可用音轨");
                    var scratch=Path.Combine(dir,".tracks");Directory.CreateDirectory(scratch);
                    try {
                        await ExportStreams(job,dir,scratch,bv,seconds,video,audio,partStem);
                        break;
                    } catch(ExpiredMedia) { if(attempt>=1) throw new IOException("媒体地址失效，请重试"); }
                }
            }
            string cache=Path.Combine(job.Dir,".tracks");
            if(job.TitleDirectory && Directory.Exists(cache) && !Directory.EnumerateFileSystemEntries(cache).Any())Directory.Delete(cache);
            if(errors.Count>0)throw new IOException(string.Join("；",errors));
            if(subtitlesNeedLogin)throw new LoginNeeded();
            job.ExportNote=missingSubs==0?"":" · "+missingSubs+" 个分 P 无可用字幕";
        }
        class ExpiredMedia:IOException {}
        async Task<string> GetTrack(object track,string dir,string label,string bv,Job job) {
            var uri=new Uri(MediaUrl(track));
            if(uri.Scheme!="https" && uri.Scheme!="http") throw new InvalidDataException("无效的媒体地址");
            uri=new UriBuilder(uri){Scheme="https",Port=-1}.Uri;
            string key=Hash(label+"|"+Str(track,"id")+"|"+Str(track,"codecs")+"|"+Str(track,"bandwidth")+"|"+uri.AbsolutePath);
            string file=Path.Combine(dir,key+".track");
            if(File.Exists(file)&&new FileInfo(file).Length>0) return file;
            var backup=Field(track,"backupUrl") as object[]??Field(track,"backup_url") as object[]??new object[0];
            var sources=new[]{uri.AbsoluteUri}.Concat(backup.Select(Convert.ToString)).Distinct().ToArray();
            for(int index=0;index<sources.Length;index++) {
                var candidate=new UriBuilder(sources[index]) {Scheme="https",Port=-1};
                try {await Transfer(candidate.Uri,bv,file,n=>SetStatus(job,label+" "+n));break;}
                catch(HttpRequestException) {if(index==sources.Length-1)throw;}
                catch(ExpiredMedia) {if(index==sources.Length-1)throw;}
            }
            return file;
        }
        internal static async Task Transfer(Uri uri,string bv,string file,Action<string> update) {
            string part=file+".part",validator=part+".etag";
            for(int pass=0;pass<2;pass++) {
                long offset=pass==0&&File.Exists(part)&&File.Exists(validator)?new FileInfo(part).Length:0;
                using(var req=new HttpRequestMessage(HttpMethod.Get,uri)) {
                    req.Headers.Referrer=new Uri("https://www.bilibili.com/video/"+bv);
                    req.Headers.UserAgent.ParseAdd("Mozilla/5.0");
                    if(offset>0) {
                        req.Headers.Range=new RangeHeaderValue(offset,null);
                        req.Headers.TryAddWithoutValidation("If-Range",File.ReadAllText(validator));
                    }
                    using(var res=await media.SendAsync(req,HttpCompletionOption.ResponseHeadersRead)) {
                        if(res.StatusCode==HttpStatusCode.Forbidden||res.StatusCode==HttpStatusCode.Unauthorized||res.StatusCode==HttpStatusCode.Gone) throw new ExpiredMedia();
                        if(offset>0 && res.StatusCode==HttpStatusCode.RequestedRangeNotSatisfiable) continue;
                        res.EnsureSuccessStatusCode();
                        var range=res.Content.Headers.ContentRange;
                        if(res.StatusCode==HttpStatusCode.PartialContent) {
                            if(range==null || range.From!=offset || !range.Length.HasValue || range.To!=range.Length-1) throw new IOException("续传区间不匹配");
                        } else offset=0;
                        long? total=range==null?res.Content.Headers.ContentLength:range.Length;
                        var stamp=res.Headers.ETag;
                        string tag=stamp!=null&&!stamp.IsWeak?stamp.ToString():res.Content.Headers.LastModified.HasValue?res.Content.Headers.LastModified.Value.ToString("R"):null;
                        using(var dest=new FileStream(part,offset==0?FileMode.Create:FileMode.Append,FileAccess.Write,FileShare.Read,81920,true)) {
                            if(tag!=null) AtomicText(validator,tag); else if(File.Exists(validator))File.Delete(validator);
                            using(var src=await res.Content.ReadAsStreamAsync()) {
                                var buffer=new byte[131072];int n;var watch=Stopwatch.StartNew();
                                while((n=await src.ReadAsync(buffer,0,buffer.Length))>0) {
                                    await dest.WriteAsync(buffer,0,n);
                                    if(watch.ElapsedMilliseconds>=400){update(total>0?(dest.Position*100/total)+"%":dest.Position/1048576+" MB");watch.Restart();}
                                }
                            }
                            if(dest.Length==0 || (total.HasValue && dest.Length!=total.Value)) throw new IOException("媒体传输未完成");
                            dest.Flush(true);
                        }
                        File.Move(part,file); if(File.Exists(validator))File.Delete(validator); return;
                    }
                }
            }
            throw new IOException("服务器未确认续传范围");
        }
        static string Q(string path){return "\""+path+"\"";}
        static string Ffmpeg(string args) {
            var info=new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ffmpeg.exe"),"-nostdin -hide_banner -v error -xerror "+args){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            using(var p=Process.Start(info)){
                var output=p.StandardOutput.ReadToEndAsync();var error=p.StandardError.ReadToEndAsync();
                p.WaitForExit();Task.WaitAll(output,error);
                if(p.ExitCode!=0)throw new IOException("FFmpeg："+error.Result.Trim());
                return output.Result;
            }
        }
        static void Mux(string video,string audio,string file,int seconds) {
            Ffmpeg("-y -i "+Q(video)+(audio==null?"":" -i "+Q(audio))+" -map 0:v:0 "+(audio==null?"":"-map 1:a:0 ")+"-c copy -strict -2 -movflags +faststart "+Q(file));
            if(!Verified(file,seconds,audio!=null)) throw new IOException("分 P 时长校验失败");
        }
        internal static bool Verified(string path,int seconds,bool audio) {
            return VerifyTrack(path,seconds,"v") && (!audio || VerifyTrack(path,seconds,"a"));
        }
        static bool VerifyTrack(string path,int seconds,string track) {
                var output=Ffmpeg("-i "+Q(path)+" -map 0:"+track+":0 -c copy -progress pipe:1 -f null -");
                var matches=Regex.Matches(output,@"(?m)^out_time_us=(\d+)");
                long us;
                if(matches.Count==0||!long.TryParse(matches[matches.Count-1].Groups[1].Value,out us)||Math.Abs(us/1000000d-seconds)>Math.Max(1,Math.Min(3,seconds*0.02))) return false;
            
            return true;
        }
    }
}
