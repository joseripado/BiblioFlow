using BiblioFlow.Desktop.Services;

namespace BiblioFlow.Desktop.Dao;

/// <summary>
/// FACTORY pattern: builds the Supabase DAOs from the shared <see cref="SupabaseDataRestClient"/>,
/// so every DAO uses the same HTTP client, project URL and signed-in session.
/// To change the storage (for example a local database), only this factory has to change.
/// </summary>
public sealed class DaoFactory(SupabaseDataRestClient dataClient) : IDaoFactory
{
    private readonly SupabaseDataRestClient _dataClient =
        dataClient ?? throw new ArgumentNullException(nameof(dataClient));

    public IBookDao CreateBookDao() => new SupabaseBookDao(_dataClient);

    public ICopyDao CreateCopyDao() => new SupabaseCopyDao(_dataClient);

    public ILoanDao CreateLoanDao() => new SupabaseLoanDao(_dataClient);
}
