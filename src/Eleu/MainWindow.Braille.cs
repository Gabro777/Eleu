using Eleu.Braille;
using Eleu.Documents;
using Eleu.Editor;
using Eleu.UI;

namespace Eleu;

// Braille: current line in Braille, printing or BRF file, and preview.
public sealed partial class MainWindow
{
    private const float BrailleLineFontSize = 20f;
    private static readonly char[] LineBreakAndRowEnd = ['\n', '\r'];

    private readonly Label _brailleLine;
    private string? _lastTranslatedLine;

    /// <summary>
    /// Aiuto > Resoconto per l'assistenza sul desktop: the report of the last print through the driver and the one of
    /// the last error, copied to the desktop with clear names, so they can be attached to a message without looking
    /// for hidden folders.
    /// </summary>
    private void CopySupportReportsToDesktop()
    {
        const string printName = "Eleu - resoconto stampa Braille.txt";
        var copied = new List<string>();
        try
        {
            if (File.Exists(PrintReport.FilePath))
            {
                File.Copy(PrintReport.FilePath, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), printName), overwrite: true);
                copied.Add(printName);
            }
            if (ErrorReport.CopyToDesktop())
                copied.Add(ErrorReport.DesktopName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"Impossibile copiare il resoconto sul desktop.\n\n{e.Message}", AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        ShowMessage(copied.Count switch
        {
            0 => "Non c'è ancora nessun resoconto: Eleu ne scrive uno quando stampa in Braille tramite il driver di Windows e quando qualcosa va storto.",
            1 => $"Il resoconto è sul desktop: «{copied[0]}».",
            _ => $"I resoconti sono sul desktop: «{copied[0]}» e «{copied[1]}».",
        });
    }

    /// <summary>A print that failed: the details kept for the report, and a message that says what to check.</summary>
    private void ShowPrintFailure(string what, string printer, BrailleDialog window, Exception e)
    {
        ErrorReport.Save(e, $"{what} Stampante: {printer}; invio: {(window.ThroughDriverChosen ? "tramite il driver" : "diretto")}; " +
            $"modello: {EmbosserModels.Key(window.ModelChosen)}; font: {window.DriverFont ?? "nessuno"}");
        MessageBox.Show(this, BraillePrinter.FailureMessage(what, e), AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    /// <summary>The Braille table for all of Eleu: saved, and the Braille line shown again with it.</summary>
    private void UseBrailleTable(string table)
    {
        BrailleTranslator.Current = table;
        _settings.BrailleTable = BrailleTranslator.Current;
        _lastTranslatedLine = null;
        if (IsHandleCreated)
            BeginInvoke(UpdateBrailleLine);
    }

    private PageFormat BrailleFormat => new(_settings.BrailleCells, _settings.BrailleLines)
    {
        Table = BrailleTranslator.Current,
        Number = _settings.BrailleNumber,
        LeftMargin = _settings.BrailleMargin,
        ParagraphIndent = _settings.BrailleParagraphIndent,
        PrintPages = _settings.BraillePrintPages,
        TableOfContents = _settings.BrailleTableOfContents,
        DoubleSpacing = _settings.BrailleDoubleSpacing,
        DoubleSided = _settings.BrailleDoubleSided,
        FoldInHalf = _settings.BrailleFold,
    };

    /// <summary>
    /// Strip at the bottom with the screen line where the cursor is, in Braille cells.
    /// It is a label: it does not take the focus and is not announced on every change,
    /// so screen reader users do not hear the line repeated at every key press.
    /// </summary>
    private Label CreateBrailleLine() => new()
    {
        Dock = DockStyle.Bottom,
        AutoSize = false,
        AutoEllipsis = true,
        UseMnemonic = false,
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(8, 0, 8, 0),
        Height = 48,
        Font = new Font("Segoe UI Symbol", BrailleLineFontSize),
        AccessibleName = "Riga in Braille",
        Visible = _settings.BrailleLine,
    };

    private void ToggleBrailleLine()
    {
        _settings.BrailleLine = !_settings.BrailleLine;
        _brailleLine.Visible = _settings.BrailleLine;
        _lastTranslatedLine = null;
        BeginInvoke(UpdateBrailleLine); // once the controls have been laid out
        _announcer.Announce(_settings.BrailleLine ? "Riga in Braille attivata" : "Riga in Braille disattivata");
    }

    private void UpdateBrailleLine()
    {
        if (_brailleLine is not { Visible: true })
            return;

        // The line as it appears on screen (wrapping with the window width).
        int row = _text.GetLineFromCharIndex(_text.SelectionStart);
        int start = _text.GetFirstCharIndexFromLine(row);
        int next = _text.GetFirstCharIndexFromLine(row + 1);
        int end = next < 0 ? _text.TextLength : next;
        var text = start < 0 ? "" : TextStructure.Readable(_text.Text[start..Math.Max(start, end)]).TrimEnd(LineBreakAndRowEnd);
        int cursorInLine = Math.Clamp(_text.SelectionStart - Math.Max(start, 0), 0, text.Length);

        // Recomputed only if the line, the cursor or the available space change.
        var key = $"{cursorInLine}|{_brailleLine.ClientSize.Width}|{text}";
        if (key == _lastTranslatedLine)
            return;
        _lastTranslatedLine = key;
        try
        {
            var cells = BrailleTranslator.Translate(text);
            int visibleCells = VisibleCells();
            if (cells.Length > visibleCells)
            {
                // A Braille cell is wider than a letter: if the line does not fit, the piece
                // around the cursor is shown, as a Braille display does.
                int cellsAtCursor = BrailleTranslator.Translate(text[..cursorInLine]).Length;
                int startAt = Math.Clamp(cellsAtCursor - visibleCells / 3, 0, cells.Length - visibleCells);
                cells = cells.Substring(startAt, visibleCells);
            }
            _brailleLine.Text = cells;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            _brailleLine.Text = "Braille non disponibile";
        }
    }

    private int VisibleCells()
    {
        var sample = new string('⠿', 20);
        int cellWidth = Math.Max(1, TextRenderer.MeasureText(sample, _brailleLine.Font, Size.Empty, TextFormatFlags.NoPadding).Width / 20);
        return Math.Max(1, (_brailleLine.ClientSize.Width - _brailleLine.Padding.Horizontal) / cellWidth - 1);
    }

    /// <summary>The cells follow the zoom, for low-vision users.</summary>
    private void FitBrailleLineToZoom()
    {
        var old = _brailleLine.Font;
        _brailleLine.Font = new Font(old.FontFamily, BrailleLineFontSize * _settings.Zoom);
        _brailleLine.Height = (int)(48 * _settings.Zoom);
        old.Dispose();
        _lastTranslatedLine = null;
        if (IsHandleCreated)
            BeginInvoke(UpdateBrailleLine);
    }

    /// <summary>File > Salva come Braille, BRF (toFile) or File > Stampa braille.</summary>
    private void Braille(bool toFile)
    {
        if (!CheckBeforeBraille(toFile ? "&Salva comunque" : "&Stampa comunque"))
            return;
        if (TranslateToBraille() is not List<BrailleParagraph> translated)
            return;
        // The table can be changed in the window: the document is translated again with it, once per table.
        var byTable = new Dictionary<string, List<BrailleParagraph>> { [BrailleTranslator.Current] = translated };
        List<BrailleParagraph> ParagraphsWith(string table)
        {
            if (!byTable.TryGetValue(table, out var paragraphs))
                byTable[table] = paragraphs = TranslateToBraille(table) ?? translated;
            return paragraphs;
        }

        IReadOnlyList<string> printers = toFile ? [] : BraillePrinter.Installed();
        if (!toFile && printers.Count == 0)
        {
            MessageBox.Show(this, "Non ci sono stampanti installate.", AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        var heading = BrailleTitle();
        using var window = new BrailleDialog(printers, _settings.BraillePrinter, BrailleFormat with { Title = _settings.BrailleHeading ? heading : null },
            format => CountPages(ParagraphsWith(format.Table), format),
            toFile ? "Salva come Braille (BRF)" : "Stampa braille", withFile: toFile, headingInCells: heading,
            printTestPage: toFile ? null : PrintBrailleTestPage,
            delivery: toFile ? null : new BrailleDelivery(_settings.BrailleDriverPrinters, DriverBraillePrinting.BrailleFonts(), _settings.BrailleDriverFont,
                new SizeF(_settings.BrailleDriverPaperWidth, _settings.BrailleDriverPaperHeight))
            {
                Models = _settings.BrailleModels,
                LeftMargin = _settings.BrailleDriverLeftMargin,
                TopMargin = _settings.BrailleDriverTopMargin,
            });
        if (window.ShowDialog(this) != DialogResult.OK)
            return;

        if (FitToDriverPaper(window, window.Format) is not PageFormat chosen)
            return;
        if (!toFile)
        {
            _settings.BraillePrinter = window.Printer;
            _settings.BrailleDriverPrinters = [.. window.DriverPrinters];
            _settings.BrailleModels = new(window.Models);
            if (window.DriverFont is string font)
                _settings.BrailleDriverFont = font;
            (_settings.BrailleDriverPaperWidth, _settings.BrailleDriverPaperHeight) = (window.DriverPaper.Width, window.DriverPaper.Height);
            (_settings.BrailleDriverLeftMargin, _settings.BrailleDriverTopMargin) = (window.DriverLeftMargin, window.DriverTopMargin);
        }
        _settings.BrailleCells = chosen.CellsPerLine;
        _settings.BrailleLines = chosen.LinesPerPage;
        _settings.BrailleNumber = chosen.Number;
        _settings.BrailleHeading = chosen.Title is not null;
        _settings.BrailleMargin = chosen.LeftMargin;
        _settings.BrailleParagraphIndent = chosen.ParagraphIndent;
        _settings.BraillePrintPages = chosen.PrintPages;
        _settings.BrailleTableOfContents = chosen.TableOfContents;
        _settings.BrailleDoubleSpacing = chosen.DoubleSpacing;
        _settings.BrailleDoubleSided = chosen.DoubleSided;
        _settings.BrailleFold = chosen.FoldInHalf;
        if (chosen.Table != BrailleTranslator.Current)
        {
            // The table chosen here becomes Eleu's table: the Braille line, the check and 6-key typing use it too.
            UseBrailleTable(chosen.Table);
            if (chosen.Title is not null)
                chosen = chosen with { Title = BrailleTitle(chosen.Table) };
        }
        _settings.Save();

        List<List<string>> all;
        int wholeInTheWindow;
        try
        {
            all = Paginate(ParagraphsWith(chosen.Table), chosen);
            wholeInTheWindow = chosen == window.Format ? all.Count : Paginate(ParagraphsWith(window.Format.Table), window.Format).Count;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            MessageBox.Show(this, $"La traduzione in Braille non è disponibile.\n\n{e.Message}", AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        var (from, to) = window.Range;
        // Fewer lines per page make more pages: the whole document stays the whole document.
        if (chosen != window.Format && from == 1 && to >= wholeInTheWindow)
            to = all.Count;
        var pages = all.Skip(from - 1).Take(to - from + 1).ToList();
        var data = BrfFormat.Byte(pages);
        var howManyPages = pages.Count == 1 ? "1 pagina" : $"{pages.Count} pagine";

        string done;
        if (window.Printer is string printer)
        {
            try
            {
                SendToBraillePrinter(window, printer, pages, chosen, DocumentName, window.Copies);
                done = $"Inviate {howManyPages} Braille a {printer}";
            }
            catch (Exception e) when (BraillePrinter.IsPrintFailure(e))
            {
                ShowPrintFailure($"Impossibile stampare in Braille su {printer}.", printer, window, e);
                return;
            }
        }
        else
        {
            using var dialog = new SaveFileDialog
            {
                Title = "Salva il file Braille",
                Filter = "File Braille (*.brf)|*.brf",
                FileName = Path.GetFileNameWithoutExtension(DocumentName),
                InitialDirectory = InitialFolder(),
                AddExtension = true,
                OverwritePrompt = true,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK)
                return;
            try
            {
                File.WriteAllBytes(dialog.FileName, data);
                done = $"Salvato {Path.GetFileName(dialog.FileName)}, {howManyPages} Braille";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, $"Impossibile salvare il file Braille.\n\n{e.Message}", AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
        }

        if (window.InkCopy && SaveInkCopy(pages, chosen, from, all.Count) is string pdf)
            done += $". Copia in nero salvata: {pdf}";
        AnnounceShortly(done);
    }

    /// <summary>The Braille pages with the letters underneath, as a PDF for who does not read Braille; the file name, or null.</summary>
    private string? SaveInkCopy(List<List<string>> pages, PageFormat format, int firstNumber, int total)
    {
        using var dialog = new SaveFileDialog
        {
            Title = "Salva la copia in nero",
            Filter = "PDF (*.pdf)|*.pdf",
            FileName = $"{Path.GetFileNameWithoutExtension(DocumentName)} - Braille in nero",
            InitialDirectory = InitialFolder(),
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return null;
        try
        {
            Cursor = Cursors.WaitCursor;
            var pdf = InkCopy.Pdf(pages, format.CellsPerLine, format.LinesPerPage, BrailleTranslator.BackTranslate,
                DocumentTitle, firstNumber, total);
            File.WriteAllBytes(dialog.FileName, pdf);
            return Path.GetFileName(dialog.FileName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show(this, $"Impossibile salvare la copia in nero.\n\n{e.Message}", AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return null;
        }
        finally
        {
            Cursor = Cursors.Default;
        }
    }

    /// <summary>
    /// The test page (from the Braille window): numbered cells and lines, to see how many really fit on the sheet,
    /// and a line of symbols to check the printer's Braille table.
    /// </summary>
    private void PrintBrailleTestPage(BrailleDialog window)
    {
        if (window.Printer is not string printer)
            return;
        try
        {
            if (FitToDriverPaper(window, window.Format) is not PageFormat format)
                return;
            SendToBraillePrinter(window, printer, TestPage.Pages(format, text => BrailleTranslator.Translate(text, format.Table)), format, "Eleu - pagina di prova", copies: 1);
            _announcer.Announce($"Pagina di prova inviata a {printer}");
        }
        catch (Exception e) when (BraillePrinter.IsPrintFailure(e))
        {
            ShowPrintFailure($"Impossibile stampare la pagina di prova su {printer}.", printer, window, e);
        }
    }

    /// <summary>
    /// Through the driver Eleu itself puts the lines on the sheet: when more cells or lines are asked for than fit on the
    /// sheet chosen in the window, the extra ones would be cut. Says so and offers to use as many as fit; null = the user gives up.
    /// </summary>
    private PageFormat? FitToDriverPaper(BrailleDialog window, PageFormat format)
    {
        if (!window.ThroughDriverChosen || window.DriverFont is not string font)
            return format;
        // A font without the table of BRF files can be chosen, but the dots could come out wrong: asked every time.
        if (!DriverBraillePrinting.HasBrfTable(font) && MessageBox.Show(this,
                $"Il font {font} non usa la tabella dei file Braille: alcuni punti potrebbero uscire sbagliati.\n\n" +
                (DriverBraillePrinting.IsEightDot(font) ? BrailleDialog.EightDotHint : BrailleDialog.OtherTableHint) +
                "\n\nVuoi stampare lo stesso con questo font?",
                AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return null;
        var paper = window.DriverPaper;
        int cells, lines;
        try
        {
            (cells, lines) = DriverBraillePrinting.Capacity(paper, font, window.DriverLeftMargin, window.DriverTopMargin);
        }
        catch (Exception e) when (BraillePrinter.IsPrintFailure(e))
        {
            MessageBox.Show(this, e.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return null;
        }
        if (format.CellsPerLine <= cells && format.LinesPerPage <= lines)
            return format;
        var fitting = format with { CellsPerLine = Math.Min(format.CellsPerLine, cells), LinesPerPage = Math.Min(format.LinesPerPage, lines) };
        var answer = MessageBox.Show(this,
            $"Sul foglio scelto ({paper.Width:0.##} per {paper.Height:0.##} pollici), con il font {font}, " +
            $"ci stanno al massimo {cells} celle per riga e {lines} righe per pagina. Hai chiesto {format.CellsPerLine} celle e " +
            $"{format.LinesPerPage} righe: quelle in più verrebbero tagliate.\n\n" +
            $"Vuoi stampare con {fitting.CellsPerLine} celle e {fitting.LinesPerPage} righe?\n\n" +
            "Se il foglio nella stampante è più grande, scegli la sua misura in «Misura del foglio».",
            AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        return answer == DialogResult.Yes ? fitting : null;
    }

    /// <summary>
    /// The pages to the Braille printer, as chosen in the window: the BRF file as it is (the printer's own settings
    /// apply), or through the Windows driver with its Braille font (one page per sheet, double-sided as chosen here).
    /// </summary>
    /// <param name="copies">How many copies: the ones chosen in the window, 1 for the test page.</param>
    private static void SendToBraillePrinter(BrailleDialog window, string printer, List<List<string>> pages, PageFormat format, string name, int copies)
    {
        if (!window.ThroughDriverChosen)
        {
            // Index and Enabling Technologies embossers get their settings with their commands; the copies go with the
            // commands to Index ones, one after the other to the others.
            BraillePrinter.Print(printer, EmbosserModels.Job(window.ModelChosen, pages, format, copies), name);
            return;
        }
        if (window.DriverFont is not string font)
            throw new InvalidOperationException(
                "Non trovo il font Braille del driver della stampante. Il driver di ViewPlus lo installa insieme alla stampante: se manca, reinstalla il driver, oppure scegli l'invio diretto.");
        DriverBraillePrinting.Print(printer, pages, font, window.DriverPaper, format.DoubleSided, name,
            left: window.DriverLeftMargin, top: window.DriverTopMargin, copies: copies);
    }

    /// <summary>The Braille pages, with numbers and table of contents translated into Braille.</summary>
    private static List<List<string>> Paginate(List<BrailleParagraph> paragraphs, PageFormat format) =>
        Paginator.Paginate(paragraphs, format, text => BrailleTranslator.Translate(text, format.Table));

    /// <summary>The pages the document takes, for the window; 0 if the translation fails (the window must still open).</summary>
    private static int CountPages(List<BrailleParagraph> paragraphs, PageFormat format)
    {
        try
        {
            return Paginate(paragraphs, format).Count;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            return 0;
        }
    }

    /// <param name="table">The liblouis table; null = the current one.</param>
    private string? BrailleTitle(string? table = null)
    {
        try
        {
            return BrailleTranslator.Translate(DocumentTitle, table ?? BrailleTranslator.Current);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private void BraillePreview()
    {
        if (TranslateToBraille() is not List<BrailleParagraph> paragraphs)
            return;

        var pages = Paginate(paragraphs, BrailleFormat with { Title = _settings.BrailleHeading ? BrailleTitle() : null });
        var rows = new List<string>();
        for (int i = 0; i < pages.Count; i++)
        {
            rows.Add($"--- Pagina {i + 1} di {pages.Count} ---");
            rows.AddRange(pages[i]);
        }
        using var window = new TextDialog("Anteprima Braille", string.Join(Environment.NewLine, rows));
        window.ShowDialog(this);
    }

    /// <summary>
    /// The document translated into Braille, one item per paragraph, with the heading level (for the table of contents) and the
    /// print page where each paragraph starts; null if empty or if the translation fails.
    /// </summary>
    /// <param name="table">The liblouis table; null = the current one.</param>
    private List<BrailleParagraph>? TranslateToBraille(string? table = null)
    {
        var model = CompleteModel();
        // The print page of each paragraph, from the same pagination as paper printing.
        var starts = TextStructure.Paragraphs(_text.Text);
        var printPages = Pagination.PageStarts(_text, _page);
        for (int i = 0; i < model.Paragraphs.Count && i < starts.Count; i++)
            model.Paragraphs[i].PrintPage = Pagination.PageOf(printPages, starts[i].Start);

        // Empty paragraphs stay (with no cells): the empty lines left in the text become blank lines on the Braille page.
        var texts = Readable.From(model).Paragraphs;
        if (texts.All(p => p.Text.Trim().Length == 0))
        {
            _announcer.Announce("Il documento è vuoto");
            return null;
        }

        try
        {
            return texts
                .Select(p => new BrailleParagraph(
                    p.Text.Trim().Length == 0 ? ""
                        : BrailleTranslator.Translate((p.Bulleted ? "- " : "") + p.Text.Replace(Pagination.PageBreak.ToString(), "").Trim(), table ?? BrailleTranslator.Current),
                    IsHeading: p.HeadingLevel > 0,
                    NewPage: p.PageBreak,
                    Level: p.HeadingLevel,
                    PrintPage: p.PrintPage))
                .ToList();
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
        {
            MessageBox.Show(this, $"La traduzione in Braille non è disponibile.\n\n{e.Message}", AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return null;
        }
    }
}
