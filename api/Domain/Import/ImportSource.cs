namespace Finance.Api.Domain.Import;

/// <summary>Which parser produced a batch.</summary>
/// <remarks>
/// Stored as <c>int</c>, with the values written down: renumbering them later would
/// silently reinterpret every existing batch.
/// </remarks>
public enum ImportSource
{
    Ofx = 0,
    Csv = 1,

    /// <summary>An <c>.xlsx</c> or <c>.xls</c>, read into the CSV path.</summary>
    Spreadsheet = 2,

    /// <summary>The bank connection (030). No file, so never a value the upload accepts.</summary>
    Pluggy = 3,
}
