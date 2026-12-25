using System.Text.RegularExpressions;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using MacSnap;

switch (args)
{
    // Refaz o logo.ico a partir do mesmo desenho do logo.svg.
    case ["icone", var svg, var ico]: Ico(File.ReadAllText(svg), ico); return 0;
    // Cria a chave que assina as atualizacoes e imprime a parte publica. Nunca troca uma que ja existe.
    case ["chave", var file]:
        using (var key = ECDsa.Create(ECCurve.NamedCurves.nistP256))
        {
            using (var to = new FileStream(file, FileMode.CreateNew)) to.Write(Encoding.ASCII.GetBytes(key.ExportPkcs8PrivateKeyPem()));
            Console.WriteLine(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
        }
        return 0;
    case ["assinar", var file, var version, var hash]:
        using (var key = ECDsa.Create())
        {
            key.ImportFromPem(File.ReadAllText(file));
            Console.WriteLine(Convert.ToBase64String(key.SignData(Encoding.UTF8.GetBytes($"MacSnap|{version}|{hash}"), HashAlgorithmName.SHA256)));
        }
        return 0;
}

var bad = 0;
using (var key = ECDsa.Create(ECCurve.NamedCurves.nistP256))
{
    var pub = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
    var good = Convert.ToBase64String(key.SignData("MacSnap|1.0.0|abc"u8, HashAlgorithmName.SHA256));
    foreach (var (name, ok, wanted) in new[]
    {
        ("certa", Updater.Signed(pub, "1.0.0", "abc", good), true), ("outra versao", Updater.Signed(pub, "1.0.1", "abc", good), false),
        ("outro hash", Updater.Signed(pub, "1.0.0", "abd", good), false), ("vazia", Updater.Signed(pub, "1.0.0", "abc", ""), false), ("lixo", Updater.Signed(pub, "1.0.0", "abc", "@@"), false),
    })
        if (ok != wanted) { bad++; Console.WriteLine($"ERRO assinatura {name}"); }
}
// A rolagem: uma pagina inventada, com cabecalho e rodape fixos, tem de voltar igual.
{
    void Must(string what, bool ok) { if (!ok) { bad++; Console.WriteLine("ERRO rolagem: " + what); } }
    const int w = 300, h = 400, page = 2600, head = 40, foot = 30;
    var dice = new Random(3);
    var doc = new byte[page * w * 4];
    for (var y = 0; y < page; y++)
        for (var x = 0; x < w; x++)
        {
            // Linhas de "texto" com espacos em branco entre elas.
            var ink = y % 22 < 12 && y % 260 < 200 && dice.Next(3) == 0 ? (byte)30 : (byte)250;
            var i = (y * w + x) * 4;
            doc[i] = doc[i + 1] = doc[i + 2] = ink; doc[i + 3] = 255;
        }
    byte[] View(int at, bool bars)
    {
        var f = doc.AsSpan(at * w * 4, h * w * 4).ToArray();
        if (!bars) return f;
        for (var y = 0; y < h; y++) if (y < head || y >= h - foot) for (var x = 0; x < w; x++) { var i = (y * w + x) * 4; (f[i], f[i + 1], f[i + 2]) = ((byte)(x % 200), (byte)(y * 3 % 200), 90); }
        return f;
    }
    foreach (var bars in new[] { false, true })
    {
        var s = new Stitch(w, h);
        s.Add(View(0, bars));
        Must("parado nao soma", !s.Add(View(0, bars)));
        var at = 0;
        foreach (var step in new[] { 120, 120, 97, 200, 120, 1, 133 }) { at += step; Must($"passo {step}", s.Add(View(at, bars))); }
        var all = s.Finish(out var tall);
        Must($"altura {tall}", tall == at + h);
        var wanted = doc.AsSpan(0, tall * w * 4).ToArray();
        int top = bars ? head : 0, end = bars ? tall - foot : tall;
        Must("conteudo, com barras: " + bars, all.AsSpan(top * w * 4, (end - top) * w * 4).SequenceEqual(wanted.AsSpan(top * w * 4, (end - top) * w * 4)));
    }
    // Uma tabela: todas as linhas iguais, menos uns poucos pontos. O ultimo passo e curto, como no fim da pagina.
    {
        var table = new byte[page * w * 4];
        for (var y = 0; y < page; y++)
            for (var x = 0; x < w; x++)
            {
                var row = y / 32;
                var ink = y % 32 is > 8 and < 20 && (x is > 60 and < 160 && (x * 7 + y % 32 * 3) % 5 < 2 || x is >= 20 and < 34 && ((row >> (x - 20) / 2) & 1) == 1);
                var i = (y * w + x) * 4;
                table[i] = table[i + 1] = table[i + 2] = ink ? (byte)30 : (byte)250; table[i + 3] = 255;
            }
        var s = new Stitch(w, h);
        var at = 0;
        s.Add(table.AsSpan(0, h * w * 4).ToArray());
        foreach (var step in new[] { 128, 192, 192, 192, 45 }) { at += step; Must($"tabela, passo {step}", s.Add(table.AsSpan(at * w * 4, h * w * 4).ToArray())); }
        // No fim a pagina nao anda, mas a barra de rolagem, na borda, muda de cor.
        var end = table.AsSpan(at * w * 4, h * w * 4).ToArray();
        for (var y = 150; y < 260; y++) end[(y * w + w - 1) * 4 + 1] = end[(y * w + w - 2) * 4 + 1] = 120;
        Must("so a barra mudou", !s.Add(end));
        var all = s.Finish(out var tall);
        Must($"tabela {tall}", tall == at + h && all.AsSpan().SequenceEqual(table.AsSpan(0, tall * w * 4)));
    }
    // O fim da pagina cai no meio de um pixel: o encaixe certo nao e exato, e um salto grande, quase so de branco, parece melhor.
    {
        var s = new Stitch(w, h);
        s.Add(View(0, false));
        s.Add(View(48, false), 80);
        byte[] one = View(59, false), two = View(60, false), half = new byte[one.Length];
        for (var i = 0; i < half.Length; i++) half[i] = (byte)((one[i] * 9 + two[i]) / 10);
        s.Add(half, 80);
        s.Finish(out var tall);
        Must($"meio pixel {tall}", tall == h + 59);
    }
    var other = new Stitch(w, h);
    other.Add(View(0, false));
    Must("pagina diferente nao encaixa", !other.Add(View(1500, false)));
}
// As traducoes: todo texto do codigo tem as suas, e nenhuma sobra.
{
    void Must(string what, bool ok) { if (!ok) { bad++; Console.WriteLine("ERRO idiomas: " + what); } }
    var root = Path.GetFullPath("..", Path.GetDirectoryName(Here())!);
    string[] Files(string folder, string pattern, bool deep = false) => Directory.GetFiles(Path.Combine(root, folder), pattern, deep ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
    var lines = Lang.Lines().ToList();
    var texts = new Dictionary<string, int>();
    foreach (var c in lines)
    {
        Must("colunas: " + c[0], c.Length == Lang.All.Length && c.All(t => t.Trim() == t && t.Length > 0));
        string Holes(string t) => string.Join(',', Regex.Matches(t, @"\{\d\}").Select(m => m.Value).Order());
        Must("espacos: " + c[0], c.All(t => Holes(t) == Holes(c[0])));
        Must("repetido: " + c[0], texts.TryAdd(c[0], 0));
    }
    void Uses(string file, string text) { if (texts.ContainsKey(text)) texts[text]++; else Must($"sem traducao em {Path.GetFileName(file)}: {text}", false); }
    foreach (var f in Files("", "*.cs").Concat(Files("instalador", "*.cs")))
        foreach (Match m in Regex.Matches(File.ReadAllText(f), "\\b[Tt]r\\(\"((?:[^\"\\\\]|\\\\.)*)\"")) Uses(f, m.Groups[1].Value);
    foreach (var f in Files("", "Settings*.xaml").Concat(Files("instalador", "*.xaml")))
        foreach (Match m in Regex.Matches(File.ReadAllText(f), "(?:Text|Content|Header|ToolTip|Title|AutomationProperties\\.Name)=\"([^\"{&][^\"]+)\"|TextBlock[^>]*>([^<>]*\\w[^<>]*)<Hyperlink"))
            if ((m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Trim() is var t && t is not ("MacSnap" or "Windows" or "Liquid Glass" or "PNG" or "JPG" or "MP4" or "GIF") && !Regex.IsMatch(t, @"^\d+$")) Uses(f, t);
    foreach (var (text, times) in texts) Must("ninguem usa: " + text, times > 0);
    // Um texto com cara de portugues solto no codigo.
    foreach (var f in Files("", "*.cs").Where(f => !f.EndsWith("Snapshots.cs")))
        foreach (var line in File.ReadLines(f).Where(l => !l.TrimStart().StartsWith('/') && !l.TrimStart().StartsWith('*')))
            foreach (Match m in Regex.Matches(Regex.Replace(line, "//.*", ""), "(?<![Tt]r\\()\"([^\"]*[À-ÖØ-ú][^\"]*)\"")) Must($"solto em {Path.GetFileName(f)}: {m.Groups[1].Value}", false);
    Lang.Use("ru");
    Must("trocar", Lang.Tr("Fechar") == "Закрыть" && Lang.Tr("{0} copiado", "{0}") == "{0} скопирован" && Lang.Tr("nada disso") == "nada disso");
    Lang.Use("pt");
    Must("portugues", Lang.Tr("Fechar") == "Fechar");
    static string Here([System.Runtime.CompilerServices.CallerFilePath] string at = "") => at;
}
Console.WriteLine(bad == 0 ? "tudo ok" : $"{bad} erros");
return bad;

static void Ico(string svg, string ico)
{
    string Between(string a, string b, int from = 0) { var i = svg.IndexOf(a, from) + a.Length; return svg[i..svg.IndexOf(b, i)]; }
    var pngs = new List<(int Size, byte[] Data)>();
    foreach (var size in new[] { 16, 20, 24, 32, 48, 64, 256 })
    {
        var v = new System.Windows.Media.DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            var small = size <= 24; // nos pequenos o traco engrossa
            dc.PushTransform(new System.Windows.Media.ScaleTransform(size / 256.0, size / 256.0));
            var top = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(Between("stop-color=\"", "\""));
            var end = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(Between("stop-color=\"", "\"", svg.LastIndexOf("<stop")));
            dc.DrawRoundedRectangle(new System.Windows.Media.LinearGradientBrush(top, end, 90), null, new(8, 8, 240, 240), 56, 56);
            var pen = new System.Windows.Media.Pen(System.Windows.Media.Brushes.White, small ? 26 : 20) { StartLineCap = System.Windows.Media.PenLineCap.Round, EndLineCap = System.Windows.Media.PenLineCap.Round, LineJoin = System.Windows.Media.PenLineJoin.Round };
            dc.DrawGeometry(null, pen, System.Windows.Media.Geometry.Parse(Between(" d=\"", "\"")));
            dc.DrawEllipse(System.Windows.Media.Brushes.White, null, new(128, 128), small ? 34 : 30, small ? 34 : 30);
        }
        var b = new System.Windows.Media.Imaging.RenderTargetBitmap(size, size, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        b.Render(v);
        var png = new MemoryStream();
        new System.Windows.Media.Imaging.PngBitmapEncoder { Frames = { System.Windows.Media.Imaging.BitmapFrame.Create(b) } }.Save(png);
        pngs.Add((size, png.ToArray()));
    }
    using var w = new BinaryWriter(File.Create(ico));
    w.Write((short)0); w.Write((short)1); w.Write((short)pngs.Count);
    var at = 6 + 16 * pngs.Count;
    foreach (var (size, data) in pngs) { w.Write((byte)size); w.Write((byte)size); w.Write((short)0); w.Write((short)1); w.Write((short)32); w.Write(data.Length); w.Write(at); at += data.Length; }
    foreach (var (_, data) in pngs) w.Write(data);
}
