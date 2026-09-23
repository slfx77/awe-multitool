namespace AweMultitool;

/// <summary>Tracks the destination picker before a captured Archive export enters the shared job owner.</summary>
internal enum ArchiveExportPickerState
{
    /// <summary>No destination choice is pending.</summary>
    Idle,

    /// <summary>The picker is open and its eventual result may admit the captured export.</summary>
    Choosing,

    /// <summary>The picker remains pending, but cancellation prevents admission when it returns.</summary>
    Canceled
}
