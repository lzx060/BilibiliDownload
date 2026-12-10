using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace BilidownPlus {
    partial class MainWindow {
        static readonly string NoticeText=string.Join(Environment.NewLine+Environment.NewLine,new[]{
            "你好，欢迎使用 Bilidown Plus！本软件由橘枳独立维护。使用前，请阅读以下说明。",
            "1. 软件功能　本软件支持查看和解析 B 站 UP 主发布的视频、多分 P 视频和图文动态，并可将所选视频、音频、字幕、封面及动态内容保存到本地。软件不提供资源上传、服务器存储或在线分享服务。",
            "2. 作品版权　视频、音频、字幕、封面及图文内容的版权和相关权利归各自权利人所有。请尊重创作者，并在获得授权或法律允许的范围内使用相关作品。",
            "3. 使用范围　本软件仅限学习交流使用。请仅下载你有权保存的内容，并遵守适用法律及 B 站平台规则。使用本人账号观看充电等受限内容时，也请遵守相应的授权范围。",
            "4. 免费分发　Bilidown Plus 免费提供，禁止以任何付费方式分发本软件，包括直接售卖、设置付费下载，以及将本软件重新打包后收费提供。",
            "5. 发布渠道　橘枳仅通过本项目的 GitHub 仓库和本人 B 站账号发布软件及更新。请认准作者发布渠道，自行核实第三方安装包的来源。",
            "6. 使用责任与反馈　使用者应依法对自己的下载、转载和传播行为负责。如发现侵权问题，可通过本项目的 GitHub Issues 联系橘枳，并附上相关链接，以便核实处理。",
            "感谢你尊重创作者。橘枳祝你使用愉快！"
        });
        static DialogResult ShowNotice(IWin32Window owner) {
            using(var dialog=new Form {Text="Bilidown Plus 使用声明",Font=new Font("Microsoft YaHei UI",10),
                StartPosition=owner==null?FormStartPosition.CenterScreen:FormStartPosition.CenterParent,
                ClientSize=new Size(660,495),MinimumSize=new Size(380,280),Padding=new Padding(14),MinimizeBox=false}){
                var body=new TextBox {Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Text=NoticeText,
                    BackColor=SystemColors.Window,Dock=DockStyle.Fill};
                var footer=new FlowLayoutPanel {Dock=DockStyle.Bottom,Height=45,Padding=new Padding(0,7,0,0),FlowDirection=FlowDirection.RightToLeft};
                var ok=new Button {Text="我已阅读",AutoSize=true,DialogResult=DialogResult.OK};
                footer.Controls.Add(ok); dialog.Controls.Add(body); dialog.Controls.Add(footer);
                dialog.AcceptButton=ok; dialog.ActiveControl=ok;
                return owner==null?dialog.ShowDialog():dialog.ShowDialog(owner);
            }
        }
        static bool ConfirmNotice(string storage) {
            string path=Path.Combine(storage,"notice-read.txt"),revision=Hash(NoticeText);
            try {
                if(File.Exists(path) && File.ReadAllText(path)==revision)return true;
            } catch(IOException){} catch(UnauthorizedAccessException){}
            if(ShowNotice(null)!=DialogResult.OK)return false;
            try {
                AtomicText(path,revision);
            } catch(IOException ex){MessageBox.Show("无法读取或保存声明阅读记录："+ex.Message);}
              catch(UnauthorizedAccessException ex){MessageBox.Show("无法访问声明阅读记录："+ex.Message);}
            return true;
        }
    }
}
