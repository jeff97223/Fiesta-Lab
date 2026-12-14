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
            using var form = new MainForm();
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

    public MainForm()
    {
        Text = "Fiesta GM Studio — Data Explorer";
        Width = 1280; Height = 800; MinimumSize = new(900, 600);
        Font = new Font("Segoe UI", 10);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        charset.Items.AddRange(["Historique CP1252", "Windows-1252", "Coréen CP949", "UTF-8", "GB2312"]);
        charset.SelectedIndex = 0;
        side.Items.AddRange(["Non précisé", "Client", "Serveur"]); side.SelectedIndex = 0;
        AddButton("Ouvrir SQLite", OpenCatalogue);
        AddButton("Ouvrir SHN", OpenShn);
        AddButton("Importer dossier SHN", ImportFolder);
        bar.Controls.AddRange([new Label { Text = "Côté", AutoSize = true, Margin = new(8, 8, 2, 0) }, side,
            version, charset]);
        AddButton("Rechercher partout", SearchAll);
        AddButton("Exporter CSV", ExportCsv);
        AddButton("Copier ID", () => CopyField("ID"));
        AddButton("Copier InxName", () => CopyField("InxName"));
        AddButton("&makeitem", MakeItem);

        var filter = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(6), WrapContents = true };
        filter.Controls.AddRange([search, column, exact]);
        var split = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(1100, 650), SplitterDistance = 315, FixedPanel = FixedPanel.Panel1 };
        split.Panel1.Controls.Add(tables); split.Panel2.Controls.Add(grid);
        Controls.Add(split); Controls.Add(filter); Controls.Add(bar); Controls.Add(status);
        tables.DisplayMember = nameof(TableRef.Label);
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
                    col.HeaderText = shown.Columns[col.DataPropertyName]!.Caption;
                    col.Width = Math.Clamp(col.HeaderText.Length * 8 + 30, 95, 250);
                    col.SortMode = DataGridViewColumnSortMode.Automatic;
                }
        };
        try { ReloadTables(); }
        catch (Exception ex) { status.Text = ex.Message; }
        status.Text = "Ouvrir le catalogue SQLite ou un SHN. Aucun fichier original n'est modifié.";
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
        ReloadTables();
        if (tables.Items.Count > 0) tables.SelectedIndex = 0;
    }
    private void ReloadTables()
    {
        changing = true;
        try
        {
            tables.Items.Clear();
            if (catalogue is not null) foreach (var t in ExplorerData.Tables(catalogue)) tables.Items.Add(t);
            foreach (var t in LocalIndex.Tables(index)) tables.Items.Add(t);
        }
        finally { changing = false; }
    }
    private async void LoadTable(TableRef t)
    {
        directFile = null;
        await RunWork(() => ExplorerData.Load(t), table => {
            SetTable(table, t.Details.Length == 0 ? t.Database : t.Details);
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
            directFile = file; tables.ClearSelected();
            SetTable(result.Table, result.Details);
            itemTable = Path.GetFileNameWithoutExtension(file).Equals("ItemInfo", StringComparison.OrdinalIgnoreCase);
        });
    }
    private async void ImportFolder()
    {
        using var dlg = new FolderBrowserDialog { Description = "Dossier client ou serveur contenant les SHN" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        string folder = dlg.SelectedPath, sourceSide = side.Text, sourceVersion = version.Text.Trim();
        if (sourceVersion.Length == 0) { Error(new ArgumentException("Renseigner la version.")); return; }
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
    private async void SearchAll()
    {
        string query = search.Text.Trim();
        if (query.Length == 0) return;
        bool whole = exact.Checked;
        var sources = tables.Items.Cast<TableRef>().ToArray();
        await RunWork(() =>
        {
            var results = new DataTable("Recherche globale");
            results.Columns.Add("Table"); results.Columns.Add("Colonne"); results.Columns.Add("Valeur"); results.Columns.Add("ID"); results.Columns.Add("InxName"); results.Columns.Add("Nom");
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
                        results.Rows.Add(source.Label, match.Caption, ExplorerData.Display(row[match]), Get("ID"), Get("InxName"), Get("Name"));
                        if (results.Rows.Count >= limit) return (results, true);
                    }
                }
                catch (Exception ex) { results.Rows.Add(source.Label, "ERREUR", ex.Message, "", "", ""); }
            }
            return (results, false);
        }, result => SetTable(result.Item1, result.Item2 ? "Recherche globale limitée à 5 000 résultats. Affiner la recherche." : "Recherche globale terminée."));
    }
    private async Task RunWork<T>(Func<T> work, Action<T> success)
    {
        if (busy) return;
        busy = true; bar.Enabled = false; tables.Enabled = false; search.Enabled = false; column.Enabled = false; exact.Enabled = false; UseWaitCursor = true;
        status.Text = "Chargement local…";
        try { var result = await Task.Run(work); if (!IsDisposed) success(result); }
        catch (Exception ex) { if (!IsDisposed) { status.Text = ex.Message; Error(ex); } }
        finally { if (!IsDisposed) { busy = false; bar.Enabled = true; tables.Enabled = true; search.Enabled = true; column.Enabled = true; exact.Enabled = true; UseWaitCursor = false; } }
    }
    private string details = "";
    private void SetTable(DataTable table, string description)
    {
        changing = true;
        current = table; details = description; itemTable = false; search.Clear();
        column.Items.Clear(); column.Items.Add(new FieldChoice(null, "Toutes les colonnes"));
        foreach (DataColumn c in table.Columns) column.Items.Add(new FieldChoice(c.ColumnName, c.Caption));
        column.SelectedIndex = 0; changing = false;
        ApplyFilter();
    }
    private sealed record FieldChoice(string? Key, string Label) { public override string ToString() => Label; }
    private void QueueFilter() { if (!changing) { debounce.Stop(); debounce.Start(); } }
    private void ApplyFilter()
    {
        if (current is null || changing) return;
        shown = ExplorerData.Filter(current, search.Text, (column.SelectedItem as FieldChoice)?.Key, exact.Checked);
        grid.DataSource = shown;
        status.Text = $"{shown.Rows.Count:N0} / {current.Rows.Count:N0} lignes — {details}";
    }
    private void ExportCsv()
    {
        if (shown is null) return;
        using var dlg = new SaveFileDialog { Filter = "CSV UTF-8|*.csv", FileName = "export.csv", OverwritePrompt = false };
        if (dlg.ShowDialog(this) == DialogResult.OK) ExplorerData.ExportCsv(shown, dlg.FileName);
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
        // Restrict to actual ItemInfo tables, not arbitrary fields or search hits.
        bool item = itemTable;
        string name = Field("InxName");
        if (item && name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            Clipboard.SetText("&makeitem " + name);
        else status.Text = "Sélectionner un objet ItemInfo dont l'InxName est non ambigu et sans espace.";
    }
}
