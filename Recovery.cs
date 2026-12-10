using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace BilidownPlus {
    partial class MainWindow {
        public class SavedWork {
            public string Id,Type,Title,Date,Detail;
            public object Raw;
            public SavedWork() {}
            public SavedWork(ListViewItem i) {
                Id=i.Name; Type=i.Text; Title=i.SubItems[1].Text; Date=i.SubItems[2].Text;
                Detail=i.SubItems[3].Text; Raw=i.Tag;
            }
            public ListViewItem Item() {
                return new ListViewItem(new[]{Type,Title,Date,Detail}) {Name=Id,Tag=Raw};
            }
        }
        public class SavedJob {
            public bool TitleDirectory;
            public string[] Parts;
            public int Cap,Exports;
            public string Sound,Codec,BaseName,Rule,UpName,UpUid,QualityLabel,AddedDate; public int Sequence;
            public SavedWork Work;
            public string Dir, Status;
            public Dictionary<string,long> Files;
        }
        public class ScanPoint {
            public string Cursor;
            public string[] Anchors=new string[0];
            public List<string> Head=new List<string>();
        }
        static JavaScriptSerializer Json() {return new JavaScriptSerializer {MaxJsonLength=int.MaxValue};}
        static void AtomicText(string path,string text) {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp=Path.Combine(Path.GetDirectoryName(path),Guid.NewGuid().ToString("N")+".tmp");
            try {
                using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var w=new StreamWriter(f,new UTF8Encoding(false))) {
                    w.Write(text); w.Flush(); f.Flush(true);
                }
                if(File.Exists(path)) File.Replace(tmp,path,null); else File.Move(tmp,path);
            } finally { if(File.Exists(tmp)) File.Delete(tmp); }
        }
        static string Hash(string value) {
            using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-","");
        }
        string ScanFile(string name) {return Path.Combine(state,"scans",scanUid,name+".json");}
        public class ScanIntent { public int Types; public string Videos,Posts; }
        void SaveScanIntent() {
            string v,p; autoRoots.TryGetValue(1,out v); autoRoots.TryGetValue(2,out p);
            AtomicText(ScanFile("active"),Json().Serialize(new ScanIntent {Types=autoTypes,Videos=v,Posts=p}));
        }
        ScanPoint Checkpoint(string feed) {
            string file=ScanFile(feed);
            return File.Exists(file)?Json().Deserialize<ScanPoint>(File.ReadAllText(file)):new ScanPoint();
        }
        bool CommitPage(string feed,ScanPoint point,string[] ids,string next,bool end) {
            bool overlap=point.Head.Count>0 && point.Anchors.Length>0 && ids.Length>=2 && ids.All(id=>point.Anchors.Contains(id));
            point.Head.AddRange(ids.Where(id=>id!=""&&!point.Head.Contains(id)).Take(Math.Max(0,120-point.Head.Count)));
            if(end||overlap) {
                point.Anchors=point.Head.Distinct().ToArray(); point.Head.Clear(); point.Cursor=null;
            } else point.Cursor=next;
            AtomicText(ScanFile(feed),Json().Serialize(point));
            return end||overlap;
        }
        void LoadCatalog() {
            string dir=Path.GetDirectoryName(ScanFile("works/sample"));
            if(!Directory.Exists(dir)) return;
            foreach(string file in Directory.EnumerateFiles(dir,"*.json")) {
                var item=Json().Deserialize<SavedWork>(File.ReadAllText(file)).Item();
                catalog[item.Name]=item;
                if(Matches(item,FilterMask)) worksTable.Items.Add(item); ScheduleCount();
            }
        }
        string JobFile(Job job) { return Path.Combine(state,"queue",Hash(job.Dir.ToUpperInvariant())+".json"); }
        void SaveJob(Job job) {
            var record=new SavedJob {TitleDirectory=job.TitleDirectory,Work=new SavedWork(job.Source),Dir=job.Dir,Status=job.Status,Parts=job.Parts,Files=job.Files,Exports=job.Exports,Cap=job.Cap,Sound=job.Sound,Codec=job.Codec,Rule=job.Rule,UpName=job.UpName,UpUid=job.UpUid,QualityLabel=job.QualityLabel,AddedDate=job.AddedDate,Sequence=job.Sequence,BaseName=job.BaseName};
            AtomicText(JobFile(job),Json().Serialize(record));
        }
        void ClearHistory() {
            var ended=jobs.Values.Where(j=>j.Status.StartsWith("已归档") || j.Status.StartsWith("失败")).ToArray();
            int cleared=0;
            downloads.BeginUpdate();
            try {
                foreach(var job in ended) {
                    File.Delete(JobFile(job));
                    jobs.Remove(job.Dir);
                    downloads.Items.Remove(job.Row);
                    cleared++;
                }
                progress.Text="已清除 "+cleared+" 条下载记录";
            } catch(IOException ex) {progress.Text="已清除 "+cleared+" 条，清除中断："+ex.Message;}
              catch(UnauthorizedAccessException ex) {progress.Text="已清除 "+cleared+" 条，访问受限："+ex.Message;}
            finally { downloads.EndUpdate(); }
        }
        static bool Intact(Job job) {
            return job.Files!=null && (job.Files.Count>0 || job.Status.Contains("无可用字幕")) && job.Files.All(f=>{
                var info=new FileInfo(Path.Combine(job.Dir,f.Key)); return info.Exists&&info.Length==f.Value&&info.Length>0;
            });
        }
        static Dictionary<string,long> Inventory(Job job) {
            var files=job.Source.Text=="视频"?(job.TitleDirectory?Directory.GetFiles(job.Dir):Directory.GetDirectories(job.Dir,"P*-*").SelectMany(p=>Directory.GetFiles(p))).Where(f=>new[]{".mp4",".srt",".jpg",".m4a",".flac",".mka"}.Contains(Path.GetExtension(f))).ToArray():
                Directory.GetFiles(job.Dir).Where(f=>Path.GetFileName(f)==(job.BaseName??"正文")+".md"||Regex.IsMatch(Path.GetFileName(f),@"^\d+\.(png|webp|jpg|gif|avif)$")).ToArray();
            return files.ToDictionary(f=>f.Substring(job.Dir.Length+1),f=>new FileInfo(f).Length);
        }
        void RestoreJobs() {
            string dir=Path.Combine(state,"queue");
            if(!Directory.Exists(dir)) return;
            foreach(string file in Directory.GetFiles(dir,"*.json").OrderBy(File.GetCreationTimeUtc)) {
                var r=Json().Deserialize<SavedJob>(File.ReadAllText(file));
                var item=r.Work.Item();
                var row=new ListViewItem(new[]{r.Work.Title,r.Work.Type,"",r.Status});
                var job=new Job {TitleDirectory=r.TitleDirectory,Source=item,Dir=r.Dir,Row=row,Parts=r.Parts,Files=r.Files,Exports=r.Exports==0?1:r.Exports,Cap=r.Cap,Sound=r.Sound,Codec=r.Codec,Rule=r.Rule,UpName=r.UpName,UpUid=r.UpUid,QualityLabel=r.QualityLabel,AddedDate=r.AddedDate,Sequence=r.Sequence,BaseName=r.BaseName};
                SetStatus(job,r.Status);jobs.Add(job.Dir,job); downloads.Items.Add(row);
                if(r.Status.StartsWith("失败") || (r.Status.StartsWith("已归档")&&Intact(job))) continue;
                SetStatus(job,"排队中"); waiting.Enqueue(job);
            }
        }
        void RetryFailed(bool checkedOnly) {
            lock(failures412) failures412.Clear();
            foreach(var job in jobs.Values.Where(j=>(!checkedOnly||j.Row.Checked)&&j.Status.StartsWith("失败"))) {
                job.Retry=true; SetStatus(job,"排队中"); SaveJob(job); waiting.Enqueue(job);
            }
            Drain();
        }
    }
}
