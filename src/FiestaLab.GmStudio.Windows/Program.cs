using System.Data;
using System.Text;
using FiestaLab.GmStudio.Data;
using FiestaLab.GmStudio.Shn;

namespace FiestaLab.GmStudio.Windows;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args.Contains("--smoke"))
        {
            using var form = new MainForm(restoreSettings: false);
            form.Shown += (_, _) => form.BeginInvoke(new Action(form.Close));
            Application.Run(form);
            return;
        }
        Application.Run(new MainForm());
    }
}

internal sealed class MainForm : Form
{
    private readonly string index = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FiestaLab", "GMStudio", "index.sqlite");
    private readonly ListBox tables = new() { Dock = DockStyle.Fill };
    private readonly ComboBox theme = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
    private IReadOnlyList<TableRef> allTables = [];
    private readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
        AllowUserToDeleteRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
        SelectionMode = DataGridViewSelectionMode.CellSelect, MultiSelect = true,
        ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText
    };
    private readonly TextBox search = new() { Width = 260, PlaceholderText = "ID, InxName, nom, texte…" };
    private readonly ComboBox column = new() { Width = 205, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox charset = new() { Width = 150, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox side = new() { Width = 100, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox version = new() { Width = 100, Text = "NA2016" };
    private readonly CheckBox exact = new() { Text = "Exact", AutoSize = true };
    private readonly Label status = new() { Dock = DockStyle.Bottom, AutoSize = false, Height = 48, Padding = new(8) };
    private readonly System.Windows.Forms.Timer debounce = new() { Interval = 250 };
    private readonly FlowLayoutPanel bar = new() { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new(6) };
    private DataTable? current;
    private DataTable? shown;
    private string? catalogue;
    private string? directFile;
    private bool busy;
    private bool changing;
    private bool itemTable;
    private readonly string settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FiestaLab", "GMStudio", "workspace.json");
    private readonly bool persistSettings;
    private string? importFolder;
    private string? clientRoot, serverRoot;
    private string[] atlasFolders = [];
    private readonly Label rootsLabel = new() { Dock = DockStyle.Top, AutoSize = false, Height = 42, Padding = new(7), AutoEllipsis = true };
    private readonly ViewHistory<ViewState> history = new(8, 2_500_000);
    private sealed record ViewState(DataTable Table, string Details, TableRef? Source, string? DirectFile, bool ItemTable, IReadOnlyList<(TableRef Source, string Field, string Value)> Navigation, string Search, string? Column, bool Exact, ColumnFilter[] Conditions);
    private bool restoringHistory;
    private TableRef? activeSource;
    private string? iconFolder;
    private IReadOnlyList<(TableRef Source, string Field, string Value)> navigation = [];
    private IdentityIndex? identityIndex;
    private readonly List<ColumnFilter> conditions = [];
    private readonly Button advanced = new() { Text = "Filtres avancés (0)", AutoSize = true };

    public MainForm(bool restoreSettings = true)
    {
        persistSettings = restoreSettings;
        Text = "Fiesta GM Studio v0.5 — Data Explorer";
        Width = 1280; Height = 800; MinimumSize = new(900, 600);
        Font = new Font("Segoe UI", 10);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        charset.Items.AddRange(["Historique CP1252", "Windows-1252", "Coréen CP949", "UTF-8", "GB2312"]);
        charset.SelectedIndex = 0;
        side.Items.AddRange(["Non précisé", "Client", "Serveur"]); side.SelectedIndex = 0;
        AddButton("Configurer client / serveur", ConfigureRoots);
        AddButton("Ouvrir SQLite", OpenCatalogue);
        AddButton("Ouvrir SHN", OpenShn);
        AddButton("Importer dossier SHN", ImportFolder);
        bar.Controls.AddRange([new Label { Text = "Côté", AutoSize = true, Margin = new(8, 8, 2, 0) }, side,
            version, charset]);
        AddButton("Recherche rapide ID / noms", SearchIdentity);
        AddButton("Recherche tous champs", SearchAll);
        AddButton("Actualiser les sources", RefreshSources);
        AddButton("Fiche détaillée", ShowDetails);
        AddButton("Ouvrir résultat", OpenResult);
        AddButton("Retour", GoBack);
        AddButton("Dossier Icon (manuel)", ChooseIconFolder);
        AddButton("Comparer deux sources", CompareSources);
        AddButton("Exporter CSV", ExportCsv);
        AddButton("Copier ID", () => CopyField("ID"));
        AddButton("Copier InxName", () => CopyField("InxName"));
        AddButton("Commandes GM", MakeItem);
        AddButton("Oublier les chemins", ForgetSettings);

        var filter = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(6), WrapContents = true };
        filter.Controls.AddRange([search, column, exact, advanced]);
        advanced.Click += (_, _) => { if (!busy) { try { EditFilters(); } catch (Exception e) { Error(e); } } };
        grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0 && !busy) { if (navigation.Count != 0) OpenResult(); else ShowDetails(); } };
        var split = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(1100, 650), SplitterDistance = 315, FixedPanel = FixedPanel.Panel1 };
        theme.Items.AddRange(["Toutes les tables", "Objets / équipements", "Monstres", "Compétences / effets", "PNJ / boutiques", "Cartes", "Quêtes", "Autres"]);
        theme.SelectedIndex = 0;
        split.Panel1.Controls.Add(tables); split.Panel1.Controls.Add(theme); split.Panel2.Controls.Add(grid);
        Controls.Add(split); Controls.Add(filter); Controls.Add(rootsLabel); Controls.Add(bar); Controls.Add(status);
        tables.DisplayMember = nameof(TableRef.Label);
        theme.SelectedIndexChanged += (_, _) => { if (!busy) ApplyTheme(); };
        tables.SelectedIndexChanged += (_, _) => { if (!changing && !busy && tables.SelectedItem is TableRef t) LoadTable(t); };
        search.TextChanged += (_, _) => QueueFilter();
        column.SelectedIndexChanged += (_, _) => QueueFilter();
        exact.CheckedChanged += (_, _) => QueueFilter();
        debounce.Tick += (_, _) => { debounce.Stop(); ApplyFilter(); };
        charset.SelectedIndexChanged += (_, _) => { if (directFile is string file && !busy) LoadShn(file); };
        grid.DataBindingComplete += (_, _) =>
        {
            if (shown is null) return;
            foreach (DataGridViewColumn col in grid.Columns)
                if (shown.Columns.Contains(col.DataPropertyName))
                {
                    if (col.DataPropertyName == "__gm_hit") { col.Visible = false; continue; }
                    col.HeaderText = shown.Columns[col.DataPropertyName]!.Caption;
                    col.Width = Math.Clamp(col.HeaderText.Length * 8 + 30, 95, 250);
                    col.SortMode = DataGridViewColumnSortMode.Automatic;
                }
        };
        status.Text = "Ouvrir le catalogue SQLite ou un SHN. Aucun fichier original n'est modifié.";
        if (restoreSettings) RestoreSettings();
        UpdateRootLabel();
        try { ReloadTables(); }
        catch (Exception ex) { status.Text = ex.Message; }
        if (restoreSettings && catalogue is not null && tables.Items.Count > 0)
            Shown += (_, _) => { if (!busy && tables.Items.Count > 0) tables.SelectedIndex = 0; };
        charset.SelectedIndexChanged += (_, _) => SaveSettings();
        side.SelectedIndexChanged += (_, _) => SaveSettings();
        version.Leave += (_, _) => SaveSettings();
    }

    private void RestoreSettings()
    {
        try
        {
            var s = WorkspaceSettings.Load(settingsPath);
            catalogue = s.Catalogue;
            iconFolder = s.IconFolder;
            importFolder = s.ImportFolder;
            clientRoot = s.ClientRoot; serverRoot = s.ServerRoot; atlasFolders = s.AtlasFolders ?? [];
            if (catalogue is not null && !File.Exists(catalogue))
            {
                status.Text = "Catalogue mémorisé introuvable : " + catalogue;
                catalogue = null;
            }
            if (side.Items.Contains(s.Side)) side.SelectedItem = s.Side;
            version.Text = s.Version ?? "NA2016";
            charset.SelectedIndex = Math.Clamp(s.EncodingIndex, 0, charset.Items.Count - 1);
        }
        catch (Exception ex) { status.Text = "Préférences non chargées : " + ex.Message; }
    }
    private void SaveSettings()
    {
        if (!persistSettings) return;
        try { new WorkspaceSettings(catalogue, iconFolder, importFolder, side.Text, version.Text, charset.SelectedIndex, clientRoot, serverRoot, atlasFolders).Save(settingsPath); }
        catch (Exception ex) { status.Text = "Préférences non enregistrées : " + ex.Message; }
    }
    private void ForgetSettings()
    {
        if (MessageBox.Show(this, "Oublier le catalogue et les dossiers mémorisés ? L'index importé et les originaux seront conservés.", "Préférences", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        catalogue = null; iconFolder = null; importFolder = null; clientRoot = null; serverRoot = null; atlasFolders = []; UpdateRootLabel();
        history.Clear(); directFile = null;
        ReloadTables();
        SetTable(new DataTable("Sources"), "Chemins oubliés ; index local conservé.");
        history.Clear(); SaveSettings();
    }
    private void AddButton(string label, Action action)
    {
        var button = new Button { Text = label, AutoSize = true };
        button.Click += (_, _) => { if (!busy) { try { action(); } catch (Exception e) { Error(e); } } };
        bar.Controls.Add(button);
    }
    private void Error(Exception ex) => MessageBox.Show(this, ex.Message, "GM Studio", MessageBoxButtons.OK, MessageBoxIcon.Error);
    private Encoding? SelectedEncoding() => charset.SelectedIndex == 0 ? null : Encoding.GetEncoding(
        new[] { 1252, 1252, 949, 65001, 936 }[charset.SelectedIndex], EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    private void OpenCatalogue()
    {
        using var dlg = new OpenFileDialog { Filter = "Catalogue SQLite|*.sqlite;*.db;*.sqlite3|Tous les fichiers|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _ = ExplorerData.Tables(dlg.FileName);
        catalogue = dlg.FileName;
        SaveSettings();
        ReloadTables();
        if (tables.Items.Count > 0) tables.SelectedIndex = 0;
    }
    private void ReloadTables()
    {
        changing = true;
        try
        {
            tables.Items.Clear();
            identityIndex = null;
            allTables = (catalogue is null ? Array.Empty<TableRef>() : ExplorerData.Tables(catalogue)).Concat(LocalIndex.Tables(index)).ToArray();
            foreach (var t in allTables.Where(MatchesTheme)) tables.Items.Add(t);
        }
        finally { changing = false; }
    }
    private bool MatchesTheme(TableRef t)
    {
        string name = (t.Imported ? t.Label.Split('|')[0] : t.Name).Trim();
        bool Starts(params string[] prefixes) => prefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        int group = Starts("Item", "Equip", "SetItem", "Weapon", "Armor", "Upgrade", "Produce") ? 1 :
            Starts("Mob", "Monster") ? 2 : Starts("Skill", "ActiveSkill", "PassiveSkill", "AbState", "ActionEffect", "AreaSkill") ? 3 :
            Starts("NPC", "Shop", "Store", "GB_") ? 4 : Starts("Map", "Field", "Instance", "Gate", "Portal") ? 5 :
            Starts("Quest") ? 6 : 7;
        return theme.SelectedIndex == 0 || theme.SelectedIndex == group;
    }
    private void ApplyTheme()
    {
        changing = true;
        try { tables.Items.Clear(); foreach (var t in allTables.Where(MatchesTheme)) tables.Items.Add(t); }
        finally { changing = false; }
    }
    private async void LoadTable(TableRef t)
    {
        await RunWork(() => ExplorerData.Load(t), table => {
            SetTable(table, t.Details.Length == 0 ? t.Database : t.Details);
            activeSource = t;
            itemTable = t.Imported ? t.Label.StartsWith("ItemInfo |", StringComparison.OrdinalIgnoreCase) : t.Name.Equals("ItemInfo", StringComparison.OrdinalIgnoreCase);
        });
    }
    private void OpenShn()
    {
        using var dlg = new OpenFileDialog { Filter = "Fichier SHN|*.shn|Tous les fichiers|*.*" };
        if (dlg.ShowDialog(this) == DialogResult.OK) LoadShn(dlg.FileName);
    }
    private async void LoadShn(string file)
    {
        var enc = SelectedEncoding();
        await RunWork(() =>
        {
            var t = ShnReader.ReadFile(file);
            var table = ExplorerData.FromShn(t, enc);
            return (Table: table, Details: $"{file} | SHA256 {t.Sha256} | mode {t.Mode} | {t.Columns.Count(x => x.Interpretation == "raw-unverified")} colonne(s) brute(s)");
        }, result =>
        {
            changing = true; tables.ClearSelected(); changing = false;
            SetTable(result.Table, result.Details);
            directFile = file;
            itemTable = Path.GetFileNameWithoutExtension(file).Equals("ItemInfo", StringComparison.OrdinalIgnoreCase);
        });
    }
    private async void ImportFolder()
    {
        using var dlg = new FolderBrowserDialog { Description = "Dossier client ou serveur contenant les SHN", SelectedPath = importFolder ?? "" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string folder = dlg.SelectedPath, sourceSide = side.Text, sourceVersion = version.Text.Trim();
        if (sourceVersion.Length == 0) { Error(new ArgumentException("Renseigner la version.")); return; }
        importFolder = folder; SaveSettings();
        var enc = SelectedEncoding();
        await RunWork(() =>
        {
            var result = new List<ImportResult>();
            try
            {
                foreach (var file in LocalIndex.Discover(folder))
                    result.Add(LocalIndex.Import(index, file, sourceSide, sourceVersion, enc));
            }
            catch (Exception ex) { result.Add(new(folder, false, false, ex.Message)); }
            return result;
        }, results =>
        {
            ReloadTables();
            var log = new DataTable("Import");
            log.Columns.Add("Fichier"); log.Columns.Add("État"); log.Columns.Add("Détail");
            foreach (var x in results) log.Rows.Add(x.File, x.Success ? x.Existing ? "Déjà indexé" : "Importé" : "Erreur", x.Message);
            SetTable(log, $"{results.Count(x => x.Success)} réussis, {results.Count(x => !x.Success)} erreurs. Chaque source reste distincte.");
        });
    }
    private void UpdateRootLabel()
    {
        rootsLabel.Text = "Client : " + (clientRoot ?? "non configuré") + Environment.NewLine +
            "Serveur : " + (serverRoot ?? "non configuré");
    }
    private void ConfigureRoots()
    {
        using var dlg = new Form { Text = "Dossiers racines Fiesta", Size = new Size(820,300), StartPosition = FormStartPosition.CenterParent };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 4, Padding = new(12) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 105));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,100));
        var client = new TextBox { Dock = DockStyle.Fill, Text = clientRoot ?? "" };
        var server = new TextBox { Dock = DockStyle.Fill, Text = serverRoot ?? "" };
        void AddPath(string label, TextBox input, int row)
        {
            var browse = new Button { Text = "Parcourir…", Dock = DockStyle.Fill };
            browse.Click += (_,_) => { using var f = new FolderBrowserDialog { SelectedPath = input.Text, Description = label }; if(f.ShowDialog(dlg)==DialogResult.OK) input.Text=f.SelectedPath; };
            layout.Controls.Add(new Label { Text=label, AutoSize=true },0,row);
            layout.Controls.Add(input,1,row); layout.Controls.Add(browse,2,row);
        }
        AddPath("Client",client,0); AddPath("Serveur",server,1);
        var note = new Label { Text = "Choisis les dossiers globaux, pas Shine / ressystem. GM Studio recherche les SHN, atlas DDS et ressources graphiques dans les sous-dossiers. Les fichiers d'origine restent intacts. Version et encodage : ceux de la barre principale.", Dock=DockStyle.Fill };
        layout.Controls.Add(note,0,2); layout.SetColumnSpan(note,3);
        var ok = new Button { Text = "Enregistrer et analyser", AutoSize=true, DialogResult=DialogResult.OK };
        layout.Controls.Add(ok,1,3); dlg.AcceptButton=ok; dlg.Controls.Add(layout);
        if(dlg.ShowDialog(this)!=DialogResult.OK) return;
        string? c = string.IsNullOrWhiteSpace(client.Text)?null:Path.GetFullPath(client.Text.Trim());
        string? s = string.IsNullOrWhiteSpace(server.Text)?null:Path.GetFullPath(server.Text.Trim());
        SourceDiscovery.ValidateRoots(c,s);
        if (c is null && s is null) { status.Text="Indiquer au moins une racine."; return; }
        if (!string.Equals(clientRoot,c,StringComparison.OrdinalIgnoreCase)) { atlasFolders=[]; iconFolder=null; }
        clientRoot=c; serverRoot=s; UpdateRootLabel(); SaveSettings(); ScanRoots();
    }
    private async void ScanRoots()
    {
        string? c=clientRoot,s=serverRoot;
        string v=version.Text.Trim();
        if (v.Length==0) { Error(new ArgumentException("Version obligatoire.")); return; }
        var enc=SelectedEncoding();
        await RunWork(() =>
        {
            var report=new DataTable("Analyse des sources");
            report.Columns.Add("Côté"); report.Columns.Add("Ressource"); report.Columns.Add("Chemin"); report.Columns.Add("État"); report.Columns.Add("Détail");
            string[] discovered=[];
            int imported=0,existing=0,errors=0;
            foreach(var pair in new[]{(Side:"Client",Root:c),(Side:"Serveur",Root:s)})
            {
                if(pair.Root is null) continue;
                try
                {
                    var scan=SourceDiscovery.Scan(pair.Root);
                    if(pair.Side=="Client") discovered=scan.AtlasFolders.ToArray();
                    report.Rows.Add(pair.Side,"Racine",scan.Root,"Analysé",$"{scan.ShnFiles.Count} SHN ; {scan.AtlasFolders.Count} dossiers DDS");
                    foreach(var folder in scan.Folders) report.Rows.Add(pair.Side,folder.Kind,folder.Path,"Détecté",folder.Count==0?"":folder.Count.ToString());
                    foreach(var warning in scan.Warnings) { errors++; report.Rows.Add(pair.Side,"Analyse",pair.Root,"Avertissement",warning); }
                    foreach(var file in scan.ShnFiles)
                    {
                        var r=LocalIndex.Import(index,file,pair.Side,v,enc);
                        if(!r.Success) errors++; else if(r.Existing) existing++; else imported++;
                        report.Rows.Add(pair.Side,"SHN",file,r.Success?(r.Existing?"Déjà indexé":"Importé"):"Erreur",r.Message);
                    }
                }
                catch(Exception e) { errors++; report.Rows.Add(pair.Side,"Racine",pair.Root,"Erreur",e.Message); }
            }
            return (report,discovered,imported,existing,errors);
        }, result =>
        {
            atlasFolders=result.discovered; SaveSettings(); ReloadTables();
            SetTable(result.report,$"{result.imported} nouveaux SHN, {result.existing} déjà indexés, {result.errors} erreurs/avertissements ; {atlasFolders.Length} dossiers DDS client. Anciennes variantes conservées.");
        });
    }
    private void RefreshSources()
    {
        if(clientRoot is not null || serverRoot is not null) { ScanRoots(); return; }
        ReloadTables();
        if (tables.Items.Count > 0) tables.SelectedIndex = 0;
        else status.Text = "Sources actualisées.";
    }
    private async void SearchIdentity()
    {
        string query = search.Text.Trim();
        if (query.Length == 0) return;
        bool whole = exact.Checked;
        var sources = allTables.ToArray();
        var cached = identityIndex;
        await RunWork(() =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var idx = cached ?? IdentityIndex.Build(sources);
            long buildMs = cached is null ? clock.ElapsedMilliseconds : 0;
            clock.Restart();
            var hits = idx.Search(query, whole);
            long queryMs = clock.ElapsedMilliseconds;
            var results = new DataTable("Recherche rapide");
            results.Columns.Add("Table"); results.Columns.Add("Colonne"); results.Columns.Add("Valeur");
            results.Columns.Add("ID"); results.Columns.Add("InxName"); results.Columns.Add("Nom"); results.Columns.Add("__gm_hit", typeof(int));
            var nav = new List<(TableRef Source, string Field, string Value)>();
            foreach (var hit in hits.Hits) { results.Rows.Add(hit.Source.Label, hit.Field, hit.Value, hit.Id, hit.InxName, hit.Name, nav.Count); nav.Add((hit.Source, hit.Field, hit.Value)); }
            foreach (var error in idx.Errors) results.Rows.Add("ERREUR", "", error, "", "", "", -1);
            return (idx, results, hits.Truncated, buildMs, queryMs, nav);
        }, result =>
        {
            identityIndex = result.idx;
            SetTable(result.results, $"Index session : {result.idx.IndexedTables} tables, {result.idx.IndexedValues:N0} valeurs ; construction {result.buildMs} ms ; recherche {result.queryMs} ms ; {result.idx.Errors.Count} erreur(s)." +
                (result.Truncated ? " Limite 5 000 correspondances." : ""));
            navigation = result.nav;
        });
    }
    private async void OpenResult()
    {
        if (grid.CurrentRow?.DataBoundItem is not DataRowView row || !row.Row.Table.Columns.Contains("__gm_hit")) return;
        int n = (int)row.Row["__gm_hit"];
        if (n < 0 || n >= navigation.Count) return;
        var hit = navigation[n];
        await RunWork(() =>
        {
            var data = ExplorerData.Load(hit.Source);
            var cols = data.Columns.Cast<DataColumn>().Where(c => ExplorerData.OriginalName(c).Equals(hit.Field, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (cols.Length != 1) throw new InvalidDataException("Champ de recherche ambigu : ouvrir la table brute.");
            return ExplorerData.Filter(data, hit.Value, cols[0].ColumnName, true);
        }, result =>
        {
            changing = true; tables.ClearSelected(); changing = false;
            SetTable(result, $"{hit.Source.Label} | {hit.Field} = {hit.Value} | {hit.Source.Details}");
            activeSource = hit.Source;
            itemTable = RelatedRecords.LogicalName(hit.Source).Equals("ItemInfo", StringComparison.OrdinalIgnoreCase);
        });
    }

    private void ChooseIconFolder()
    {
        using var dlg = new FolderBrowserDialog { Description = "Dossier Icon du client Fiesta (atlas DDS)", SelectedPath = iconFolder ?? "" };
        if (dlg.ShowDialog(this) == DialogResult.OK) { iconFolder = dlg.SelectedPath; SaveSettings(); status.Text = "Dossier Icon : " + iconFolder; }
    }

    private void ShowDetails()
    {
        if (grid.CurrentRow?.DataBoundItem is not DataRowView row) return;
        string logical = activeSource is TableRef selected ? RelatedRecords.LogicalName(selected) :
            directFile is not null ? Path.GetFileNameWithoutExtension(directFile) : "";
        ShowRecord(row.Row, logical, details, 0);
    }
    private void ShowRecord(DataRow record, string logical, string provenance, int depth)
    {
        if (depth >= 8) { status.Text = "Limite de 8 fiches imbriquées ; fermer une fiche pour revenir."; return; }
        using var dlg = new Form { Text = $"Fiche — {logical} — {RelatedRecords.Field(record, "Name") ?? RelatedRecords.Field(record, "InxName") ?? record.Table.TableName}", Size = new Size(950, 700), StartPosition = FormStartPosition.CenterParent };
        var body = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            ClipboardCopyMode = DataGridViewClipboardCopyMode.EnableAlwaysIncludeHeaderText };
        body.DataSource = AdvancedQuery.Details(record);
        var source = new TextBox { Dock = DockStyle.Top, ReadOnly = true, Multiline = true, Height = 62, Text = provenance };
        var tabs = new TabControl { Dock = DockStyle.Fill };
        var raw = new TabPage("Champs originaux"); raw.Controls.Add(body); tabs.TabPages.Add(raw);
        var rules = RelatedRecords.Rules(logical);
        var related = new TabPage("Données liées");
        var choices = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
        var relationGrid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells };
        var message = new Label { Dock = DockStyle.Bottom, Height = 54, AutoEllipsis = true };
        var preview = new PictureBox { Dock = DockStyle.Right, Width = 100, SizeMode = PictureBoxSizeMode.Zoom };
        related.Controls.Add(relationGrid); related.Controls.Add(preview); related.Controls.Add(choices); related.Controls.Add(message);
        tabs.TabPages.Add(related);
        foreach (var rule in rules)
            foreach (var target in allTables.Where(t => RelatedRecords.LogicalName(t).Equals(rule.Target, StringComparison.OrdinalIgnoreCase)))
                choices.Items.Add(new RelationChoice(rule, target));
        if (choices.Items.Count == 0) message.Text = "Aucune table liée ouverte/importée. Les champs originaux restent disponibles.";
        else message.Text = "Choisir explicitement une source ; les variantes ne sont jamais fusionnées.";
        choices.SelectedIndexChanged += (_, _) =>
        {
            if (choices.SelectedItem is not RelationChoice choice) return;
            preview.Image?.Dispose(); preview.Image = null;
            try
            {
                using var data = ExplorerData.Load(choice.Source);
                var result = RelatedRecords.Match(record, choice.Rule, choice.Source, data);
                relationGrid.DataSource = result.Rows;
                foreach (DataGridViewColumn col in relationGrid.Columns)
                    if (result.Rows.Columns.Contains(col.DataPropertyName)) col.HeaderText = result.Rows.Columns[col.DataPropertyName]!.Caption;
                message.Text = $"{result.Status} — {result.Rows.Rows.Count} ligne(s) — {choice.Source.Label}";
                if (choice.Rule.From.Length == 2 && result.Rows.Rows.Count == 1)
                    TryIcon(result.Rows.Rows[0], preview, message);
            }
            catch (Exception e) { relationGrid.DataSource = null; message.Text = e.Message; }
        };
        var openRelated = new Button { Dock = DockStyle.Bottom, Text = "Ouvrir la fiche liée (double-clic)", Height = 32 };
        void FollowRelation()
        {
            if (choices.SelectedItem is RelationChoice choice && relationGrid.CurrentRow?.DataBoundItem is DataRowView relatedRow)
                ShowRecord(relatedRow.Row, RelatedRecords.LogicalName(choice.Source), choice.Source.Label + " | " + choice.Source.Details + " | " + choice.Source.Database, depth + 1);
        }
        openRelated.Click += (_, _) => FollowRelation();
        relationGrid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) FollowRelation(); };
        related.Controls.Add(openRelated);
        if (choices.Items.Count > 0) choices.SelectedIndex = 0;
        var tools = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        var commandButton = new Button { Text = "Commandes GM", AutoSize = true };
        commandButton.Click += (_, _) => ShowCommands(record, logical, dlg);
        var close = new Button { Text = "Retour / Fermer", AutoSize = true, DialogResult = DialogResult.Cancel };
        tools.Controls.AddRange([commandButton, close]);
        // Raw icon references from an explicitly selected source are also supported.
        if (RelatedRecords.Field(record, "IconFile") is not null)
        {
            var icon = new PictureBox { Dock = DockStyle.Right, Width = 100, SizeMode = PictureBoxSizeMode.Zoom };
            var iconInfo = new Label { Dock = DockStyle.Bottom, Height = 44 };
            raw.Controls.Add(icon); raw.Controls.Add(iconInfo);
            TryIcon(record, icon, iconInfo);
            dlg.FormClosed += (_, _) => icon.Image?.Dispose();
        }
        dlg.FormClosed += (_, _) => preview.Image?.Dispose();
        dlg.Controls.Add(tabs); dlg.Controls.Add(source); dlg.Controls.Add(tools); dlg.CancelButton = close; dlg.ShowDialog(this);
    }
    private sealed record RelationChoice(RelationRule Rule, TableRef Source)
    {
        public override string ToString() => Rule.Label + " — " + Source.Label;
    }
    private void TryIcon(DataRow row, PictureBox preview, Label info)
    {
        string? file = RelatedRecords.Field(row, "IconFile");
        string? indexValue = RelatedRecords.Field(row, "IconIndex") ?? RelatedRecords.Field(row, "Icon");
        if (file is null || indexValue is null || file == "-") return;
        info.Text += $" | Icône {file} #{indexValue}";
        if (iconFolder is null && atlasFolders.Length == 0) { info.Text += " — aucune ressource DDS détectée"; return; }
        if (!int.TryParse(indexValue, out int tile)) { info.Text += " — index invalide"; return; }
        try { string path = SourceDiscovery.ResolveAtlas(file, atlasFolders, iconFolder); preview.Image = IconAtlas.Load(path, tile); }
        catch (Exception ex) { info.Text += " — " + ex.Message; }
    }
    private void EditFilters()
    {
        if (current is null) return;
        using var dlg = new Form { Text = "Filtres combinés (ET)", Size = new Size(820, 420), StartPosition = FormStartPosition.CenterParent };
        var fields = current.Columns.Cast<DataColumn>().Select(c => new FieldChoice(c.ColumnName, c.Caption)).ToArray();
        var work = conditions.ToList();
        var list = new ListBox { Dock = DockStyle.Fill };
        var selectors = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new(8) };
        var field = new ComboBox { Width = 235, DropDownStyle = ComboBoxStyle.DropDownList };
        field.Items.AddRange(fields.Cast<object>().ToArray());
        if (fields.Length != 0) field.SelectedIndex = 0;
        var op = new ComboBox { Width = 130, DropDownStyle = ComboBoxStyle.DropDownList };
        op.Items.AddRange(["Contient", "Égale", "Différent", "Au moins", "Au plus", "Vide", "NULL"]); op.SelectedIndex = 0;
        var val = new TextBox { Width = 150 };
        var add = new Button { Text = "Ajouter", AutoSize = true };
        var remove = new Button { Text = "Supprimer", AutoSize = true };
        void Render()
        {
            list.Items.Clear();
            foreach (var f in work) list.Items.Add($"{fields.First(x => x.Key == f.Column).Label} — {op.Items[(int)f.Operator]} — {f.Value}");
        }
        add.Click += (_, _) =>
        {
            if (field.SelectedItem is not FieldChoice f || f.Key is not string key) return;
            work.Add(new(key, (FilterOperator)op.SelectedIndex, val.Text)); Render();
        };
        remove.Click += (_, _) => { if (list.SelectedIndex >= 0) { work.RemoveAt(list.SelectedIndex); Render(); } };
        selectors.Controls.AddRange([field, op, val, add, remove]);
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new(8) };
        var apply = new Button { Text = "Appliquer", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Annuler", AutoSize = true, DialogResult = DialogResult.Cancel };
        bottom.Controls.AddRange([apply, cancel]); dlg.Controls.Add(list); dlg.Controls.Add(selectors); dlg.Controls.Add(bottom);
        dlg.AcceptButton = apply; dlg.CancelButton = cancel; Render();
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        // Validate before replacing the active filters.
        _ = AdvancedQuery.Filter(current, search.Text, (column.SelectedItem as FieldChoice)?.Key, exact.Checked, work);
        conditions.Clear(); conditions.AddRange(work); advanced.Text = $"Filtres avancés ({conditions.Count})"; ApplyFilter();
    }
    private async void SearchAll()
    {
        string query = search.Text.Trim();
        if (query.Length == 0) return;
        bool whole = exact.Checked;
        var sources = allTables.ToArray();
        await RunWork(() =>
        {
            var results = new DataTable("Recherche globale");
            results.Columns.Add("Table"); results.Columns.Add("Colonne"); results.Columns.Add("Valeur"); results.Columns.Add("ID"); results.Columns.Add("InxName"); results.Columns.Add("Nom"); results.Columns.Add("__gm_hit", typeof(int));
            var nav = new List<(TableRef Source, string Field, string Value)>();
            const int limit = 5000;
            foreach (var source in sources)
            {
                try
                {
                    using var data = ExplorerData.Load(source);
                    foreach (DataRow row in data.Rows)
                    {
                        var cols = data.Columns.Cast<DataColumn>().ToArray();
                        var match = cols.FirstOrDefault(c => row[c] is not DBNull && (whole
                            ? ExplorerData.Display(row[c]).Equals(query, StringComparison.OrdinalIgnoreCase)
                            : ExplorerData.Display(row[c]).Contains(query, StringComparison.OrdinalIgnoreCase)));
                        if (match is null) continue;
                        string Get(string field)
                        {
                            var col = cols.FirstOrDefault(c => ExplorerData.OriginalName(c).Equals(field, StringComparison.OrdinalIgnoreCase));
                            return col is null ? "" : ExplorerData.Display(row[col]);
                        }
                        results.Rows.Add(source.Label, match.Caption, ExplorerData.Display(row[match]), Get("ID"), Get("InxName"), Get("Name"), nav.Count);
                        nav.Add((source, ExplorerData.OriginalName(match), ExplorerData.Display(row[match])));
                        if (results.Rows.Count >= limit) return (results, true, nav);
                    }
                }
                catch (Exception ex) { results.Rows.Add(source.Label, "ERREUR", ex.Message, "", "", "", -1); }
            }
            return (results, false, nav);
        }, result => { SetTable(result.Item1, result.Item2 ? "Recherche globale limitée à 5 000 résultats. Affiner la recherche." : "Recherche globale terminée."); navigation = result.Item3; });
    }
    private async void CompareSources()
    {
        if (allTables.Count < 2) { status.Text = "Ouvrir ou importer au moins deux tables à comparer."; return; }
        using var dlg = new Form { Text = "Comparer une ligne — clés exactes", Width = 740, Height = 290, StartPosition = FormStartPosition.CenterParent };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 5, Padding = new(12) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 115)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var a = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(TableRef.Label) };
        var b = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = nameof(TableRef.Label) };
        a.Items.AddRange(allTables.Cast<object>().ToArray()); b.Items.AddRange(allTables.Cast<object>().ToArray());
        a.SelectedIndex = tables.SelectedItem is TableRef selected ? Math.Max(0, a.Items.IndexOf(selected)) : 0;
        b.SelectedIndex = a.SelectedIndex == 0 ? 1 : 0;
        var key = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        key.Items.AddRange(["ID", "InxName"]); key.SelectedIndex = 0;
        var value = new TextBox { Dock = DockStyle.Fill, Text = Field("ID") };
        key.SelectedIndexChanged += (_, _) => value.Text = Field(key.Text);
        var ok = new Button { Text = "Comparer", DialogResult = DialogResult.OK, AutoSize = true };
        layout.Controls.Add(new Label { Text = "Source A", AutoSize = true }, 0, 0); layout.Controls.Add(a, 1, 0);
        layout.Controls.Add(new Label { Text = "Source B", AutoSize = true }, 0, 1); layout.Controls.Add(b, 1, 1);
        layout.Controls.Add(new Label { Text = "Clé", AutoSize = true }, 0, 2); layout.Controls.Add(key, 1, 2);
        layout.Controls.Add(new Label { Text = "Valeur exacte", AutoSize = true }, 0, 3); layout.Controls.Add(value, 1, 3);
        layout.Controls.Add(ok, 1, 4); dlg.Controls.Add(layout); dlg.AcceptButton = ok;
        if (dlg.ShowDialog(this) != DialogResult.OK || a.SelectedItem is not TableRef left || b.SelectedItem is not TableRef right) return;
        string field = key.Text, input = value.Text;
        if (left == right || input.Length == 0) { Error(new ArgumentException("Deux sources distinctes et une clé sont nécessaires.")); return; }
        await RunWork(() =>
        {
            using var l = ExplorerData.Load(left);
            using var r = ExplorerData.Load(right);
            return ExplorerData.CompareRows(l, r, field, input);
        }, result => { SetTable(result, $"A : {left.Label} | B : {right.Label} | {field}={input}"); });
    }
    private async Task RunWork<T>(Func<T> work, Action<T> success)
    {
        if (busy) return;
        busy = true; bar.Enabled = false; tables.Enabled = false; theme.Enabled = false; advanced.Enabled = false; search.Enabled = false; column.Enabled = false; exact.Enabled = false; UseWaitCursor = true;
        status.Text = "Chargement local…";
        try { var result = await Task.Run(work); if (!IsDisposed) success(result); }
        catch (Exception ex) { if (!IsDisposed) { status.Text = ex.Message; Error(ex); } }
        finally { if (!IsDisposed) { busy = false; bar.Enabled = true; tables.Enabled = true; theme.Enabled = true; advanced.Enabled = true; search.Enabled = true; column.Enabled = true; exact.Enabled = true; UseWaitCursor = false; } }
    }
    private string details = "";
    private void SetTable(DataTable table, string description)
    {
        if (!restoringHistory && current is not null)
        {
            var snapshot = new ViewState(current, details, activeSource, directFile, itemTable, navigation,
                search.Text, (column.SelectedItem as FieldChoice)?.Key, exact.Checked, conditions.ToArray());
            if (!history.Push(snapshot, (long)current.Rows.Count * Math.Max(1, current.Columns.Count))) history.Clear();
        }
        changing = true;
        current = table; details = description; itemTable = false; activeSource = null; directFile = null; navigation = []; search.Clear(); conditions.Clear(); advanced.Text = "Filtres avancés (0)";
        column.Items.Clear(); column.Items.Add(new FieldChoice(null, "Toutes les colonnes"));
        foreach (DataColumn c in table.Columns) if (c.ColumnName != "__gm_hit") column.Items.Add(new FieldChoice(c.ColumnName, c.Caption));
        column.SelectedIndex = 0; changing = false;
        ApplyFilter();
    }
    private void GoBack()
    {
        if (!history.TryPop(out var previous)) { status.Text = "Aucun historique de consultation."; return; }
        restoringHistory = true;
        try
        {
            changing = true; tables.ClearSelected(); changing = false;
            SetTable(previous.Table, previous.Details);
            changing = true;
            activeSource = previous.Source; directFile = previous.DirectFile; itemTable = previous.ItemTable; navigation = previous.Navigation;
            search.Text = previous.Search; exact.Checked = previous.Exact; conditions.AddRange(previous.Conditions);
            advanced.Text = $"Filtres avancés ({conditions.Count})";
            foreach (FieldChoice f in column.Items)
                if (f.Key == previous.Column) { column.SelectedItem = f; break; }
            changing = false; ApplyFilter();
        }
        finally { restoringHistory = false; changing = false; }
    }
    private sealed record FieldChoice(string? Key, string Label) { public override string ToString() => Label; }
    private void QueueFilter() { if (!changing) { debounce.Stop(); debounce.Start(); } }
    private void ApplyFilter()
    {
        if (current is null || changing) return;
        shown = AdvancedQuery.Filter(current, search.Text, (column.SelectedItem as FieldChoice)?.Key, exact.Checked, conditions);
        grid.DataSource = shown;
        status.Text = $"{shown.Rows.Count:N0} / {current.Rows.Count:N0} lignes — {details}";
    }
    private void ExportCsv()
    {
        if (shown is null) return;
        using var dlg = new SaveFileDialog { Filter = "CSV UTF-8|*.csv", FileName = "export.csv", OverwritePrompt = false };
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            if (shown.Columns.Contains("__gm_hit"))
            {
                using var exported = shown.Copy(); exported.Columns.Remove("__gm_hit"); ExplorerData.ExportCsv(exported, dlg.FileName);
            }
            else ExplorerData.ExportCsv(shown, dlg.FileName);
        }
    }
    private string Field(string name)
    {
        if (grid.CurrentRow?.DataBoundItem is not DataRowView row) return "";
        var cols = row.Row.Table.Columns.Cast<DataColumn>().Where(c => ExplorerData.OriginalName(c).Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
        return cols.Length == 1 ? ExplorerData.Display(row.Row[cols[0]]) : "";
    }
    private void CopyField(string name)
    {
        string text = Field(name);
        if (text.Length != 0) Clipboard.SetText(text);
        else status.Text = $"Champ {name} absent, vide ou ambigu dans la ligne sélectionnée.";
    }
    private void MakeItem()
    {
        if (grid.CurrentRow?.DataBoundItem is not DataRowView row) return;
        string logical = activeSource is TableRef selected ? RelatedRecords.LogicalName(selected) :
            directFile is not null ? Path.GetFileNameWithoutExtension(directFile) : "";
        ShowCommands(row.Row, logical, this);
    }
    private void ShowCommands(DataRow row, string logical, IWin32Window owner)
    {
        bool item = logical.Equals("ItemInfo", StringComparison.OrdinalIgnoreCase);
        bool map = logical.Equals("MapInfo", StringComparison.OrdinalIgnoreCase);
        bool npc = logical.Equals("ShineNPC", StringComparison.OrdinalIgnoreCase);
        if (!item && !map && !npc)
        {
            MessageBox.Show(owner, "Commandes disponibles sur ItemInfo, MapInfo et ShineNPC.", "GM Studio");
            return;
        }
        using var dlg = new Form { Text = item ? "Préparer &makeitem" : "Préparer &linkto", Size = new Size(650, 310), StartPosition = FormStartPosition.CenterParent };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(12), WrapContents = true };
        var note = new Label { Dock = DockStyle.Top, Height = 66, Padding = new(8), Text = item
            ? "ID recommandé. Quantité limitée au MaxLot de cette source. Le serveur vérifie aussi le type, l'autorisation et le sac."
            : "Coordonnées brutes de la source, à confirmer. Le serveur doit connaître la carte et valider la position." };
        var preview = new TextBox { Dock = DockStyle.Top, ReadOnly = true };
        var copy = new Button { Text = "Copier la commande", Dock = DockStyle.Bottom, Height = 38 };
        var mode = new CheckBox { Text = "Utiliser ID", Checked = true, AutoSize = true };
        var quantity = new NumericUpDown { Minimum = 1, Maximum = Math.Max(1, int.TryParse(RelatedRecords.Field(row, "MaxLot"), out int max) ? max : 1), Value = 1, Width = 90 };
        var x = new TextBox { Width = 120, Text = RelatedRecords.Field(row, map ? "RegenX" : "Coord-X") ?? "" };
        var y = new TextBox { Width = 120, Text = RelatedRecords.Field(row, map ? "RegenY" : "Coord-Y") ?? "" };
        string mapName = RelatedRecords.Field(row, map ? "MapName" : "Map") ?? "";
        if (item) flow.Controls.AddRange([mode, new Label { Text = "Quantité", AutoSize = true }, quantity]);
        else flow.Controls.AddRange([new Label { Text = mapName + "   X", AutoSize = true }, x, new Label { Text = "Y", AutoSize = true }, y]);
        void Update()
        {
            try
            {
                preview.Text = item ? GmCommands.MakeItem(row, (int)quantity.Value, mode.Checked)
                    : GmCommands.LinkTo(mapName, int.Parse(x.Text, System.Globalization.CultureInfo.InvariantCulture),
                        int.Parse(y.Text, System.Globalization.CultureInfo.InvariantCulture));
                copy.Enabled = true;
            }
            catch (Exception ex) { preview.Text = ex.Message; copy.Enabled = false; }
        }
        mode.CheckedChanged += (_, _) => Update(); quantity.ValueChanged += (_, _) => Update();
        x.TextChanged += (_, _) => Update(); y.TextChanged += (_, _) => Update();
        copy.Click += (_, _) => { if (copy.Enabled) { Clipboard.SetText(preview.Text); dlg.Close(); } };
        dlg.Controls.Add(preview); dlg.Controls.Add(flow); dlg.Controls.Add(note); dlg.Controls.Add(copy);
        Update(); dlg.ShowDialog(owner);
    }
}
