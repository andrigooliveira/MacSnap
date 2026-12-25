namespace MacSnap;

/// <summary>Junta quadros de uma pagina que rola em uma imagem so. Os quadros tem todos o mesmo tamanho, em BGRA.</summary>
sealed class Stitch(int width, int height)
{
    const int Samples = 96;
    readonly int _stride = width * 4;
    readonly List<byte[]> _rows = []; // pedacos ja aceitos, sem o rodape
    byte[]? _last;
    int _step, _foot;

    /// <summary>A altura do que ja foi juntado.</summary>
    public int Height { get; private set; }
    public int Width => width;

    /// <summary>Aceita o proximo quadro. false: nada andou ou nao deu para encaixar.</summary>
    /// <param name="most">O maximo que a pagina pode ter andado, ou 0 se nao se sabe.</param>
    public bool Add(byte[] frame, int most = 0)
    {
        if (_last is null)
        {
            _last = frame.ToArray();
            _rows.Add(frame.ToArray());
            Height = height;
            return true;
        }
        var d = Shift(_last, frame, most > 0 ? most : height, out var foot);
        if (d <= 0) return false;
        if (_rows.Count == 1) { _rows[0] = _rows[0][..((height - foot) * _stride)]; _foot = foot; Height = height - foot; }
        // O rodape fixo pode mudar de tamanho; vale o do primeiro encaixe, para as faixas continuarem coladas.
        var from = height - _foot - d;
        if (from < 0) return false;
        _rows.Add(frame.AsSpan(from * _stride, d * _stride).ToArray());
        Height += d;
        _step = d;
        frame.CopyTo(_last, 0);
        return true;
    }

    /// <summary>A imagem inteira, com o rodape fixo uma vez so, no fim.</summary>
    public byte[] Finish(out int total)
    {
        total = Height + _foot;
        var all = GC.AllocateUninitializedArray<byte>(total * _stride);
        var at = 0;
        foreach (var r in _rows) { r.CopyTo(all, at); at += r.Length; }
        if (_foot > 0) _last!.AsSpan((height - _foot) * _stride).CopyTo(all.AsSpan(at));
        return all;
    }

    /// <summary>Quantas linhas o conteudo subiu entre dois quadros, ou 0.</summary>
    int Shift(byte[] a, byte[] b, int most, out int foot)
    {
        // Cabecalho e rodape que nao se mexem ficam fora da comparacao.
        int head = 0;
        foot = 0;
        while (head < height && Same(a, b, head)) head++;
        if (head == height) return 0;
        while (foot < height - head && Same(a, b, height - 1 - foot)) foot++;
        int top = head, bottom = height - foot, tall = bottom - top;
        if (tall < 24) return 0;
        int[] ga = Signature(a), gb = Signature(b);
        var best = double.MaxValue;
        var costs = new double[tall];
        Array.Fill(costs, double.MaxValue);
        var least = Math.Max(16, tall / 12); // sobra minima entre os dois quadros
        for (var d = 0; d <= Math.Min(tall - least, most); d++) // zero: so algo pequeno mudou, como a barra de rolagem
        {
            double sum = 0;
            var rows = tall - d;
            var hop = Math.Max(1, rows / 160);
            var n = 0;
            for (var y = 0; y < rows; y += hop, n++)
            {
                int ia = (top + d + y) * Samples, ib = (top + y) * Samples, row = 0;
                for (var x = 0; x < Samples; x++) row += Math.Abs(ga[ia + x] - gb[ib + x]);
                sum += Math.Min(row / (double)Samples, 60); // uma faixa animada nao estraga o resto
                if (sum / n > best * 4 + 40 && n > 40) break;
            }
            costs[d] = sum / Math.Max(1, n);
            if (costs[d] < best) best = costs[d];
        }
        if (best > 9) return 0;
        // Linhas parecidas, como as de uma tabela, quase encaixam em varios lugares: ai vale a conta com todos os pixels.
        var close = Enumerable.Range(0, tall).Where(d => costs[d] <= best + 0.6).OrderBy(d => costs[d]).Take(48).ToArray();
        if (close.Length > 1)
        {
            Parallel.ForEach(close, d => costs[d] = Exact(a, b, top, d, tall - d));
            best = close.Min(d => costs[d]);
        }
        // Se ainda empatar, o conteudo e mesmo igual: o mais parecido com o passo anterior ou, sem ele, o menor.
        if (costs[0] <= best * 1.05 + 0.0005) return 0;
        var choice = 0;
        foreach (var d in close.Order())
            if (costs[d] <= best * 1.05 + 0.0005 && (choice == 0 || _step > 0 && Math.Abs(d - _step) < Math.Abs(choice - _step))) choice = d;
        return choice;
    }

    /// <summary>A diferenca media entre as linhas que os dois quadros teriam em comum.</summary>
    double Exact(byte[] a, byte[] b, int top, int d, int rows)
    {
        long sum = 0;
        for (var y = 0; y < rows; y++)
        {
            ReadOnlySpan<byte> x = a.AsSpan((top + d + y) * _stride, _stride), z = b.AsSpan((top + y) * _stride, _stride);
            if (x.SequenceEqual(z)) continue;
            for (var i = 1; i < _stride; i += 4) sum += Math.Min(60, Math.Abs(x[i] - z[i]));
        }
        return sum / (double)((long)rows * width);
    }

    bool Same(byte[] a, byte[] b, int y) => a.AsSpan(y * _stride, _stride).SequenceEqual(b.AsSpan(y * _stride, _stride));

    /// <summary>O brilho de algumas colunas de cada linha.</summary>
    int[] Signature(byte[] p)
    {
        var s = new int[height * Samples];
        Parallel.For(0, height, y =>
        {
            for (var x = 0; x < Samples; x++)
            {
                var i = y * _stride + (int)((x + 0.5) * width / Samples) * 4;
                s[y * Samples + x] = (p[i] + p[i + 1] * 2 + p[i + 2]) >> 2;
            }
        });
        return s;
    }
}
