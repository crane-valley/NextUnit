using System.Globalization;

namespace NextUnit.Internal;

// CurrentCulture flows through an AsyncLocal, so concurrent tests cannot see each other's culture.
internal readonly struct CultureScope : IDisposable
{
    private readonly CultureInfo? _originalCulture;
    private readonly CultureInfo? _originalUICulture;

    private CultureScope(CultureInfo? originalCulture, CultureInfo? originalUICulture)
    {
        _originalCulture = originalCulture;
        _originalUICulture = originalUICulture;
    }

    // Captured even when nothing is declared, because the test itself may change them.
    public static CultureScope Enter(CultureInfo? culture, CultureInfo? uiCulture)
    {
        var scope = new CultureScope(CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);

        if (culture is not null)
        {
            CultureInfo.CurrentCulture = culture;
        }

        if (uiCulture is not null)
        {
            CultureInfo.CurrentUICulture = uiCulture;
        }

        return scope;
    }

    public static (CultureInfo? Culture, CultureInfo? UICulture) Resolve(TestCultureInfo declared)
    {
        var culture = declared.CultureName is null ? null : CultureInfo.GetCultureInfo(declared.CultureName);
        var uiCulture = declared.UICultureName is null ? null : CultureInfo.GetCultureInfo(declared.UICultureName);
        return (culture, uiCulture);
    }

    public void Dispose()
    {
        // Assigning writes through an AsyncLocal and allocates, so an untouched culture is left alone.
        if (_originalCulture is not null && !ReferenceEquals(CultureInfo.CurrentCulture, _originalCulture))
        {
            CultureInfo.CurrentCulture = _originalCulture;
        }

        if (_originalUICulture is not null && !ReferenceEquals(CultureInfo.CurrentUICulture, _originalUICulture))
        {
            CultureInfo.CurrentUICulture = _originalUICulture;
        }
    }
}
