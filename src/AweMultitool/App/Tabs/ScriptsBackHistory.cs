using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Slfx77.Multitool.Core.Navigation;
using Slfx77.Multitool.WinUI.Shell;

namespace AweMultitool;

/// <summary>
///     Stands the Records page's Back in the window's title bar while the page is on screen, as in BMT (owner,
///     December 21: "Title bar like BMT"). The page's own button shows only where the title bar takes none.
/// </summary>
/// <remarks>
///     The page keeps deciding when Back has an object to return to by enabling its button; this follows the button.
///     The page follows links one way, so Forward never has somewhere to go. Use on the window's UI thread.
/// </remarks>
internal sealed class ScriptsBackHistory : IRecordHistoryOwner, IDisposable
{
    private readonly Button _back;
    private readonly Action _goBack;
    private readonly TitleBarRecordHistory _titleBar;

    /// <summary>Follows the page and its Back button.</summary>
    /// <param name="page">The Records page.</param>
    /// <param name="back">The page's own Back button.</param>
    /// <param name="goBack">Returns to the object opened before.</param>
    internal ScriptsBackHistory(FrameworkElement page, Button back, Action goBack)
    {
        _back = back;
        _goBack = goBack;
        _back.IsEnabledChanged += OnEnabledChanged;
        _titleBar = new TitleBarRecordHistory(page, this);
        _titleBar.Changed += OnPlaceChanged;
        ShowOwnButton();
    }

    /// <inheritdoc />
    public bool OwnsRecordNavigation => true;

    /// <inheritdoc />
    public bool CanGoBack => _back.IsEnabled;

    /// <inheritdoc />
    public bool CanGoForward => false;

    /// <inheritdoc />
    public event EventHandler? HistoryChanged;

    /// <inheritdoc />
    public void GoBack()
    {
        if (_back.IsEnabled)
        {
            _goBack();
        }
    }

    /// <inheritdoc />
    public void GoForward()
    {
    }

    /// <summary>Releases the title bar's button and stops following the page.</summary>
    public void Dispose()
    {
        _back.IsEnabledChanged -= OnEnabledChanged;
        _titleBar.Changed -= OnPlaceChanged;
        _titleBar.Dispose();
    }

    private void OnEnabledChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnPlaceChanged(object? sender, EventArgs args)
    {
        ShowOwnButton();
    }

    private void ShowOwnButton()
    {
        _back.Visibility = _titleBar.InTitleBar ? Visibility.Collapsed : Visibility.Visible;
    }
}
