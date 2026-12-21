namespace BiblioFlow.Desktop.Dao;

/// <summary>
/// FACTORY pattern: the single place that knows how to build each DAO.
/// Services and the composition root ask the factory for a DAO instead of creating
/// a concrete Supabase class themselves.
/// </summary>
public interface IDaoFactory
{
    IBookDao CreateBookDao();

    ICopyDao CreateCopyDao();

    ILoanDao CreateLoanDao();
}
