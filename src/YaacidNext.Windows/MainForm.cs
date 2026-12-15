using Microsoft.Data.SqlClient;
using YaacidNext.Core;

namespace YaacidNext.Windows;

internal sealed class MainForm : Form
{
    private readonly Dictionary<string,TextBox> fields=new();
    private readonly CheckBox tls=new(){Text="TLS (ověřuje certifikát)",Checked=true,AutoSize=true};
    private readonly CheckBox plaintext=new(){Text="Povolit nešifrované AMI ve schválené síti",AutoSize=true};
    private readonly CheckBox internalCalls=new(){Text="Interní hovory",AutoSize=true};
    private readonly CheckBox autoConnect=new(){Text="Připojit po spuštění",AutoSize=true};
    private readonly CheckBox autoStart=new(){Text="Spustit při přihlášení do Windows",AutoSize=true};
    private readonly CheckBox groupCalls=new(){Text="Také skupinové hovory podle cílových prefixů",AutoSize=true};
    private readonly CheckBox autoOpen=new(){Text="Automaticky otevřít kontakt",AutoSize=true};
    private readonly Label status=new(){Text="Odpojeno",AutoSize=true};
    private readonly Button connect=new(){Text="Připojit",AutoSize=true};
    private readonly Button save=new(){Text="Uložit nastavení",AutoSize=true};
    private readonly ListBox history=new(){Dock=DockStyle.Fill};
    private readonly ListBox diagnostics=new(){Dock=DockStyle.Fill};
    private ConnectionState? previousState;
    private int previousFailures;
    private readonly NotifyIcon tray=new(){Icon=System.Drawing.SystemIcons.Application,Text="YAACID-Next",Visible=true};
    private readonly System.Windows.Forms.Timer timer=new(){Interval=500};
    private CancellationTokenSource? stop;
    private AmiClient? client;
    private Task? running;
    private bool exiting, closing;
    public MainForm(bool startInTray)
    {
        Text="YAACID-Next"; Width=760; Height=610; MinimumSize=new(580,400);
        var shell=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(8)};
        shell.RowStyles.Add(new(SizeType.Percent,100)); shell.RowStyles.Add(new(SizeType.AutoSize));
        var tabs=new TabControl{Dock=DockStyle.Fill};
        shell.Controls.Add(tabs,0,0); Controls.Add(shell);
        TableLayoutPanel Page(string title)
        {
            var page=new TabPage(title);
            var panel=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,AutoScroll=true,Padding=new Padding(12)};
            panel.ColumnStyles.Add(new(SizeType.Absolute,210)); panel.ColumnStyles.Add(new(SizeType.Percent,100));
            page.Controls.Add(panel); tabs.TabPages.Add(page); return panel;
        }
        var root=Page("Připojení");
        void Row(string label,Control control)
        {
            int row=root.RowCount++; root.RowStyles.Add(new(SizeType.AutoSize));
            root.Controls.Add(new Label{Text=label,AutoSize=true,Margin=new Padding(3,8,3,3)},0,row);
            control.Dock=DockStyle.Top; root.Controls.Add(control,1,row);
        }
        void Field(string name,string label,bool password=false)
        {
            var box=new TextBox{UseSystemPasswordChar=password}; fields[name]=box; Row(label,box);
        }
        Field("Host","AMI server"); Field("Port","Port"); Field("User","Uživatel"); Field("Secret","Heslo",true);
        Row("",tls); Row("",plaintext); Row("",autoConnect); Row("",autoStart); root=Page("Hovory"); Field("Did","Volané číslo (DID)"); Field("Extension","Interní klapka"); Row("",internalCalls); Row("",groupCalls); Field("Prefixes","Prefixy (jeden na řádek)"); fields["Prefixes"].Multiline=true; fields["Prefixes"].Height=50;
        root=Page("ERP / SQL"); Field("Sql","SQL connection string",true); Field("Procedure","Uložená procedura");
        Field("Parameter","Parametr čísla"); Field("IdColumn","Sloupec ID"); Field("NameColumn","Sloupec jména"); Field("ExtraNameColumn","Další sloupec jména"); Field("CountColumn","Sloupec počtu shod"); Field("OrganizationAbove","Limit shod pro společnost"); Field("OrganizationIdColumn","Sloupec ID společnosti"); Field("OrganizationNameColumn","Sloupec názvu společnosti");
        Field("Exe","ERP – cesta k EXE"); Field("Args","Argumenty (jeden na řádek)");
        fields["Args"].Multiline=true; fields["Args"].Height=65; Field("OrganizationArgs","Argumenty společnosti"); fields["OrganizationArgs"].Multiline=true; fields["OrganizationArgs"].Height=65;
        Row("",autoOpen);
        var callsPage=new TabPage("Historie"); callsPage.Controls.Add(history); tabs.TabPages.Add(callsPage);
        var diagnosticsPage=new TabPage("Diagnostika"); diagnosticsPage.Controls.Add(diagnostics); tabs.TabPages.Add(diagnosticsPage);
        var footer=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,WrapContents=true};
        footer.Controls.AddRange([connect,save,status]); shell.Controls.Add(footer,0,1);
        tls.CheckedChanged+=(_,_)=>{plaintext.Enabled=!tls.Checked; if(tls.Checked) plaintext.Checked=false;};
        var menu=new ContextMenuStrip();
        menu.Items.Add("Otevřít",null,(_,_)=>{Show(); WindowState=FormWindowState.Normal; Activate();});
        menu.Items.Add("Ukončit",null,(_,_)=>{exiting=true; Close();});
        tray.ContextMenuStrip=menu; tray.DoubleClick+=(_,_)=>{Show(); WindowState=FormWindowState.Normal; Activate();};
        Resize+=(_,_)=>{if(WindowState==FormWindowState.Minimized) Hide();};
        connect.Click+=async (_,_)=>{if(running!=null) await StopAsync(); else Start();};
        save.Click+=(_,_)=>{try{var s=ReadSettings(); s.Save(); SetStartup(s.AutoStart); status.Text="Nastavení uloženo";}catch{MessageBox.Show("Nastavení se nepodařilo uložit.");}};
        timer.Tick+=async (_,_)=>{
            if(running is { IsCompleted:true } && connect.Enabled) { await StopAsync(); return; }
            if(client is { } c)
            {
                var s=c.Status;
                status.Text=$"{s.State} | Pong: {s.LastPong?.ToLocalTime():HH:mm:ss} | Výpadky: {s.Disconnects}";
                if(previousState!=s.State || previousFailures!=s.Disconnects)
                {
                    AddDiagnostic($"{s.State}: {s.Message}");
                    if(previousFailures!=s.Disconnects && s.LastFailureTime.HasValue)
                        AddDiagnostic($"Poslední výpadek {s.LastFailureTime.Value.ToLocalTime():HH:mm:ss}: {s.LastFailureReason}");
                    previousState=s.State; previousFailures=s.Disconnects;
                }
                status.ForeColor=s.State==ConnectionState.Connected?System.Drawing.Color.DarkGreen:System.Drawing.SystemColors.ControlText;
            }
        };
        timer.Start();
        try { Apply(Settings.Load()); } catch { Apply(new()); MessageBox.Show("Nastavení nelze načíst. Zkontrolujte uživatelský profil."); }
        Shown+=(_,_)=>{if(startInTray) Hide(); if(autoConnect.Checked) Start();};
        FormClosing+=ClosingAsync;
    }
    private void Apply(Settings s)
    {
        fields["Host"].Text=s.Host; fields["Port"].Text=s.Port.ToString(); fields["User"].Text=s.User; fields["Secret"].Text=s.Secret;
        tls.Checked=s.Tls; plaintext.Enabled=!s.Tls; plaintext.Checked=!s.Tls && s.PlaintextApproved; fields["Did"].Text=s.Did; fields["Extension"].Text=s.Extension; internalCalls.Checked=s.Internal;
        fields["Sql"].Text=s.Sql; fields["Procedure"].Text=s.Procedure; fields["Parameter"].Text=s.Parameter; fields["IdColumn"].Text=s.IdColumn;
        fields["NameColumn"].Text=s.NameColumn; fields["ExtraNameColumn"].Text=s.ExtraNameColumn; fields["CountColumn"].Text=s.CountColumn; fields["OrganizationAbove"].Text=s.OrganizationAbove.ToString(); fields["OrganizationIdColumn"].Text=s.OrganizationIdColumn; fields["OrganizationNameColumn"].Text=s.OrganizationNameColumn; fields["OrganizationArgs"].Text=s.OrganizationArgs; fields["Exe"].Text=s.Exe; fields["Args"].Text=s.Args;
        autoConnect.Checked=s.AutoConnect; autoStart.Checked=s.AutoStart; groupCalls.Checked=s.Group; fields["Prefixes"].Text=s.Prefixes; autoOpen.Checked=s.AutoOpen;
    }
    private Settings ReadSettings()=>new()
    {
        Host=fields["Host"].Text.Trim(),Port=int.Parse(fields["Port"].Text),User=fields["User"].Text,Secret=fields["Secret"].Text,
        Tls=tls.Checked,PlaintextApproved=!tls.Checked && plaintext.Checked,Did=fields["Did"].Text.Trim(),Extension=fields["Extension"].Text.Trim(),Internal=internalCalls.Checked,
        Sql=fields["Sql"].Text,Procedure=fields["Procedure"].Text,Parameter=fields["Parameter"].Text,IdColumn=fields["IdColumn"].Text,
        NameColumn=fields["NameColumn"].Text,ExtraNameColumn=fields["ExtraNameColumn"].Text,CountColumn=fields["CountColumn"].Text,OrganizationAbove=int.Parse(fields["OrganizationAbove"].Text),OrganizationIdColumn=fields["OrganizationIdColumn"].Text,OrganizationNameColumn=fields["OrganizationNameColumn"].Text,OrganizationArgs=fields["OrganizationArgs"].Text,Exe=fields["Exe"].Text,Args=fields["Args"].Text,
        AutoConnect=autoConnect.Checked,AutoStart=autoStart.Checked,Group=groupCalls.Checked,Prefixes=fields["Prefixes"].Text,AutoOpen=autoOpen.Checked
    };
    private static void SetStartup(bool enabled)
    {
        using var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if(enabled) key.SetValue("YaacidNext","\""+Application.ExecutablePath+"\" --tray");
        else key.DeleteValue("YaacidNext",false);
    }
    private void Start()
    {
        if(running!=null || closing) return;
        try
        {
            var s=ReadSettings();
            if(s.Did.Length==0 || !s.Did.All(char.IsAsciiDigit)) throw new ArgumentException();
            if(!s.Tls && !s.PlaintextApproved) { MessageBox.Show("Nešifrované AMI musí být výslovně povoleno pro schválenou síť."); return; }
            var c=new AmiClient(new(s.Host,s.Port,s.User,s.Secret,s.Tls));
            IContactLookup lookup=new EmptyLookup();
            if(s.Sql.Length>0)
            {
                var builder=new SqlConnectionStringBuilder(s.Sql){ConnectTimeout=5,PersistSecurityInfo=false};
                if(builder.TrustServerCertificate || builder.Encrypt==SqlConnectionEncryptOption.Optional)
                    throw new ArgumentException("SQL TLS must be validated.");
                if(string.IsNullOrWhiteSpace(s.Procedure)||string.IsNullOrWhiteSpace(s.Parameter)||string.IsNullOrWhiteSpace(s.IdColumn)||string.IsNullOrWhiteSpace(s.NameColumn)) throw new ArgumentException();
                lookup=new SqlLookup(()=>new SqlConnection(builder.ConnectionString),s.Procedure,s.Parameter,new ResultMapping(s.IdColumn,s.NameColumn,s.ExtraNameColumn,s.CountColumn,s.OrganizationAbove,s.OrganizationIdColumn,s.OrganizationNameColumn));
            }
            ContactLauncher? launcher=s.AutoOpen?new(s.Exe,s.Args.Split(["\r\n","\n"],StringSplitOptions.RemoveEmptyEntries),s.OrganizationArgs.Split(["\r\n","\n"],StringSplitOptions.RemoveEmptyEntries)):null;
            var router=new CallRouter(new(s.Did,s.Extension,s.Internal,s.Prefixes.Split(["\r\n","\n"],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries),s.Group));
            stop=new(); client=c; previousState=null; previousFailures=0; connect.Text="Odpojit";
            var token=stop.Token;
            running=Task.Run(()=>RunAsync(c,router,lookup,launcher,token));
        }
        catch { MessageBox.Show("Neplatné nastavení. Zkontrolujte DID, AMI a zabezpečení SQL."); }
    }
    private async Task RunAsync(AmiClient c,CallRouter router,IContactLookup lookup,ContactLauncher? launcher,CancellationToken token)
    {
        using var linked=CancellationTokenSource.CreateLinkedTokenSource(token);
        var ct=linked.Token;
        var pipeline=new CallPipeline(router,lookup,
            call=>Post(()=>{string caller=call.Caller.Length==0?"Neznámé číslo":call.Caller; AddHistory($"{call.Time.ToLocalTime():HH:mm:ss}  {caller}"); tray.ShowBalloonTip(5000,"Příchozí hovor",caller,ToolTipIcon.Info);}),
            (call,contact)=>{
                if(contact is null || ct.IsCancellationRequested) return;
                Post(()=>tray.ShowBalloonTip(5000,"Kontakt",contact.Name,ToolTipIcon.Info));
                launcher?.Open(contact);
            },
            ()=>Post(()=>AddHistory("Vyhledání nebo otevření kontaktu selhalo nebo byla plná fronta.")));
        Task[] tasks=[c.RunAsync(ct),pipeline.RunAsync(c.Events,ct)];
        try { await await Task.WhenAny(tasks); }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch { Post(()=>status.Text="Aplikační chyba"); }
        finally
        {
            linked.Cancel();
            try { await Task.WhenAll(tasks); } catch { }
        }
    }
    private void AddDiagnostic(string text)
    {
        diagnostics.Items.Insert(0,$"{DateTime.Now:HH:mm:ss}  {text}");
        while(diagnostics.Items.Count>100) diagnostics.Items.RemoveAt(diagnostics.Items.Count-1);
    }
    private void AddHistory(string text)
    {
        history.Items.Insert(0,text);
        while(history.Items.Count>100) history.Items.RemoveAt(history.Items.Count-1);
    }
    private void Post(Action action)
    {
        try { if(!IsDisposed && IsHandleCreated) BeginInvoke(action); } catch(InvalidOperationException) {}
    }
    private async Task StopAsync()
    {
        if(running is not { } task) return;
        connect.Enabled=false; stop?.Cancel();
        try { await task; }
        finally { running=null; stop?.Dispose(); stop=null; client=null; connect.Text="Připojit"; connect.Enabled=true; status.Text="Odpojeno"; AddDiagnostic("Odpojeno"); }
    }
    private async void ClosingAsync(object? sender,FormClosingEventArgs e)
    {
        if(!exiting && e.CloseReason==CloseReason.UserClosing){e.Cancel=true; Hide(); return;}
        if(closing) return;
        e.Cancel=true; closing=true; await StopAsync(); timer.Stop(); timer.Dispose(); tray.Dispose(); Close();
    }
}
