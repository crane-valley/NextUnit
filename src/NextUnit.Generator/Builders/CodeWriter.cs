using System.Text;

namespace NextUnit.Generator.Builders;

internal sealed class CodeWriter
{
    private const string IndentUnit = "    ";
    private const char LineFeed = '\n';

    private readonly StringBuilder _builder = new();
    private int _level;
    private bool _atLineStart = true;

    public void Indent() => _level++;

    public void Unindent() => _level--;

    public void Write(string text)
    {
        WriteIndentIfAtLineStart();
        _builder.Append(text);
    }

    public void WriteLine(string text)
    {
        WriteIndentIfAtLineStart();
        _builder.Append(text).Append(LineFeed);
        _atLineStart = true;
    }

    public void WriteLine()
    {
        _builder.Append(LineFeed);
        _atLineStart = true;
    }

    public override string ToString() => _builder.ToString();

    private void WriteIndentIfAtLineStart()
    {
        if (!_atLineStart)
        {
            return;
        }

        for (var i = 0; i < _level; i++)
        {
            _builder.Append(IndentUnit);
        }

        _atLineStart = false;
    }
}
