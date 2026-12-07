using BiblioFlow.Desktop.Models;
using BiblioFlow.Desktop.Services.Interfaces;

namespace BiblioFlow.Desktop.Services.Mock;

public sealed class MockBookService : IBookService
{
    private static readonly Guid CatLiteratura = Guid.Parse("11111111-1111-1111-1111-111111111101");
    private static readonly Guid CatIngenieria = Guid.Parse("11111111-1111-1111-1111-111111111102");
    private static readonly Guid CatCiencia = Guid.Parse("11111111-1111-1111-1111-111111111103");
    private static readonly Guid CatHistoria = Guid.Parse("11111111-1111-1111-1111-111111111104");
    private static readonly Guid CatFilosofia = Guid.Parse("11111111-1111-1111-1111-111111111105");
    private static readonly Guid CatDiseno = Guid.Parse("11111111-1111-1111-1111-111111111106");
    private static readonly Guid CatEconomia = Guid.Parse("11111111-1111-1111-1111-111111111107");

    private readonly List<Category> _categories =
    [
        new() { Id = CatLiteratura, Name = "Literature and Fiction" },
        new() { Id = CatIngenieria, Name = "Software Engineering" },
        new() { Id = CatCiencia, Name = "Science and Popular Science" },
        new() { Id = CatHistoria, Name = "History" },
        new() { Id = CatFilosofia, Name = "Philosophy and Thought" },
        new() { Id = CatDiseno, Name = "Design and Architecture" },
        new() { Id = CatEconomia, Name = "Business and Economics" }
    ];

    private readonly List<Book> _books;

    public MockBookService()
    {
        var now = DateTime.Now;
        _books =
        [
            NewSeed("El nombre de la rosa", "Umberto Eco", "978-84-264-1748-0", "Lumen", 1980, CatLiteratura, "es", 4, 3,
                "Novela histórica de misterio ambientada en una abadía benedictina del siglo XIV.", now.AddDays(-60)),
            NewSeed("Clean Architecture", "Robert C. Martin", "978-0-13-449416-6", "Prentice Hall", 2017, CatIngenieria, "en", 5, 2,
                "Guía práctica sobre principios SOLID, límites arquitectónicos y diseño sostenible de software.", now.AddDays(-58)),
            NewSeed("Cien años de soledad", "Gabriel García Márquez", "978-84-376-0494-7", "Cátedra", 1967, CatLiteratura, "es", 6, 4,
                "Crónica de la estirpe de los Buendía en el pueblo mítico de Macondo.", now.AddDays(-55)),
            NewSeed("Designing Data-Intensive Applications", "Martin Kleppmann", "978-1-4493-7332-0", "O'Reilly Media", 2017, CatIngenieria, "en", 3, 1,
                "Fundamentos de sistemas distribuidos, consistencia, replicación y procesamiento de datos a escala.", now.AddDays(-50)),
            NewSeed("La sombra del viento", "Carlos Ruiz Zafón", "978-84-08-04364-5", "Planeta", 2001, CatLiteratura, "es", 5, 3,
                "Un joven descubre un libro maldito en el Cementerio de los Libros Olvidados de Barcelona.", now.AddDays(-48)),
            NewSeed("Sapiens: De animales a dioses", "Yuval Noah Harari", "978-84-9992-421-2", "Debate", 2014, CatHistoria, "es", 4, 2,
                "Breve historia de la humanidad desde la aparición del Homo sapiens hasta la era tecnológica.", now.AddDays(-45)),
            NewSeed("Don Quijote de la Mancha", "Miguel de Cervantes", "978-84-376-2214-9", "Cátedra", 1605, CatLiteratura, "es", 7, 6,
                "Edición anotada de la obra cumbre de la literatura española.", now.AddDays(-44)),
            NewSeed("Patrones de diseño", "Erich Gamma, Richard Helm, Ralph Johnson, John Vlissides", "978-84-7829-059-8", "Addison-Wesley", 1994, CatIngenieria, "es", 3, 2,
                "Catálogo clásico de 23 patrones orientados a objetos para resolver problemas recurrentes.", now.AddDays(-40)),
            NewSeed("Domain-Driven Design", "Eric Evans", "978-0-321-12521-7", "Addison-Wesley", 2003, CatIngenieria, "en", 2, 1,
                "Modelado estratégico y táctico de dominios complejos alineado con el negocio.", now.AddDays(-38)),
            NewSeed("Cosmos", "Carl Sagan", "978-84-08-05304-0", "Planeta", 1980, CatCiencia, "es", 4, 4,
                "Un recorrido por la astronomía, la evolución cósmica y el método científico.", now.AddDays(-35)),
            NewSeed("Breve historia del tiempo", "Stephen Hawking", "978-84-9892-194-6", "Crítica", 1988, CatCiencia, "es", 3, 2,
                "Introducción divulgativa sobre agujeros negros, relatividad y origen del universo.", now.AddDays(-33)),
            NewSeed("El diseño de los objetos cotidianos", "Don Norman", "978-84-9734-974-1", "Nerea", 2013, CatDiseno, "es", 3, 3,
                "Psicología de la usabilidad, modelos conceptuales y diseño centrado en las personas.", now.AddDays(-30)),
            NewSeed("Refactoring", "Martin Fowler", "978-0-13-475759-9", "Addison-Wesley", 2018, CatIngenieria, "en", 4, 3,
                "Técnicas sistemáticas para mejorar la estructura interna de código existente.", now.AddDays(-28)),
            NewSeed("Meditaciones", "Marco Aurelio", "978-84-249-3587-0", "Gredos", 180, CatFilosofia, "es", 5, 5,
                "Reflexiones estoicas sobre el deber, la templanza y el gobierno de uno mismo.", now.AddDays(-25)),
            NewSeed("Ética a Nicómaco", "Aristóteles", "978-84-249-1657-2", "Gredos", 349, CatFilosofia, "es", 3, 2,
                "Tratado clásico sobre la virtud, la prudencia y la felicidad humana.", now.AddDays(-24)),
            NewSeed("Pensar rápido, pensar despacio", "Daniel Kahneman", "978-84-9992-215-7", "Debate", 2012, CatEconomia, "es", 4, 2,
                "Análisis de los sesgos cognitivos y los dos sistemas de toma de decisiones.", now.AddDays(-21)),
            NewSeed("La ciudad y los perros", "Mario Vargas Llosa", "978-84-204-7183-9", "Alfaguara", 1963, CatLiteratura, "es", 3, 3,
                "Retrato de la vida juvenil y la disciplina dentro del Colegio Militar Leoncio Prado.", now.AddDays(-20)),
            NewSeed("Historia de España contada para escépticos", "Juan Eslava Galán", "978-84-08-09627-6", "Planeta", 2010, CatHistoria, "es", 2, 1,
                "Recorrido ameno por los episodios clave de la historia peninsular.", now.AddDays(-18)),
            NewSeed("The Pragmatic Programmer", "David Thomas, Andrew Hunt", "978-0-13-595705-9", "Addison-Wesley", 2019, CatIngenieria, "en", 4, 4,
                "Buenas prácticas de oficio, automatización, diseño ortogonal y responsabilidad profesional.", now.AddDays(-16)),
            NewSeed("El universo elegante", "Brian Greene", "978-84-8432-781-3", "Crítica", 1999, CatCiencia, "es", 2, 2,
                "Divulgación sobre teoría de cuerdas, dimensiones ocultas y unificación física.", now.AddDays(-14)),
            NewSeed("Sistemas de diseño", "Alla Kholmatova", "978-1-907828-44-7", "Smashing Media", 2017, CatDiseno, "es", 2, 1,
                "Arquitectura visual modular, patrones compartidos y lenguaje de diseño en equipos.", now.AddDays(-12)),
            NewSeed("El arte de la estrategia", "Avinash Dixit, Barry Nalebuff", "978-84-95348-49-4", "Antoni Bosch", 2010, CatEconomia, "es", 3, 3,
                "Teoría de juegos aplicada a la negociación, la economía y la toma de decisiones.", now.AddDays(-10)),
            NewSeed("Pedro Páramo", "Juan Rulfo", "978-84-376-0418-3", "Cátedra", 1955, CatLiteratura, "es", 4, 4,
                "Obra esencial de la narrativa hispanoamericana ambientada en Comala.", now.AddDays(-8)),
            NewSeed("SPQR: Una historia de la antigua Roma", "Mary Beard", "978-84-9892-955-3", "Crítica", 2016, CatHistoria, "es", 3, 2,
                "Historia social y política de Roma desde sus orígenes míticos hasta el siglo III.", now.AddDays(-5)),
            NewSeed("El mundo de Sofía", "Jostein Gaarder", "978-84-7844-815-9", "Siruela", 1991, CatFilosofia, "es", 5, 4,
                "Novela divulgativa que recorre la historia de la filosofía occidental.", now.AddDays(-3))
        ];
    }

    public Task<IReadOnlyList<Category>> GetCategoriesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<Category> ordered = _categories
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return Task.FromResult(ordered);
    }

    public Task<PagedResult<Book>> GetBooksAsync(BookQuery query, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(query);

        IEnumerable<Book> filtered = _books;

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var term = query.SearchText.Trim();
            filtered = filtered.Where(b =>
                b.Title.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                b.Authors.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                b.Isbn.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        if (query.CategoryId.HasValue)
        {
            filtered = filtered.Where(b => b.CategoryId == query.CategoryId.Value);
        }

        IOrderedEnumerable<Book> sorted = (query.SortField, query.SortDescending) switch
        {
            (BookSortField.Title, false) => filtered.OrderBy(b => b.Title, StringComparer.CurrentCultureIgnoreCase),
            (BookSortField.Title, true) => filtered.OrderByDescending(b => b.Title, StringComparer.CurrentCultureIgnoreCase),
            (BookSortField.Authors, false) => filtered.OrderBy(b => b.Authors, StringComparer.CurrentCultureIgnoreCase),
            (BookSortField.Authors, true) => filtered.OrderByDescending(b => b.Authors, StringComparer.CurrentCultureIgnoreCase),
            (BookSortField.Isbn, false) => filtered.OrderBy(b => b.Isbn, StringComparer.OrdinalIgnoreCase),
            (BookSortField.Isbn, true) => filtered.OrderByDescending(b => b.Isbn, StringComparer.OrdinalIgnoreCase),
            (BookSortField.CategoryName, false) => filtered.OrderBy(b => b.CategoryName, StringComparer.CurrentCultureIgnoreCase),
            (BookSortField.CategoryName, true) => filtered.OrderByDescending(b => b.CategoryName, StringComparer.CurrentCultureIgnoreCase),
            (BookSortField.Publisher, false) => filtered.OrderBy(b => b.Publisher ?? string.Empty, StringComparer.CurrentCultureIgnoreCase),
            (BookSortField.Publisher, true) => filtered.OrderByDescending(b => b.Publisher ?? string.Empty, StringComparer.CurrentCultureIgnoreCase),
            (BookSortField.PublicationYear, false) => filtered.OrderBy(b => b.PublicationYear ?? int.MaxValue),
            (BookSortField.PublicationYear, true) => filtered.OrderByDescending(b => b.PublicationYear ?? int.MinValue),
            _ => filtered.OrderBy(b => b.Title, StringComparer.CurrentCultureIgnoreCase)
        };

        var materialized = sorted.ThenBy(b => b.Id).ToList();
        var pageSize = Math.Max(1, query.PageSize);
        var totalCount = materialized.Count;
        var totalPages = totalCount == 0 ? 1 : (int)Math.Ceiling(totalCount / (double)pageSize);
        var currentPage = Math.Clamp(query.Page, 1, totalPages);

        var pageItems = materialized
            .Skip((currentPage - 1) * pageSize)
            .Take(pageSize)
            .Select(b => b.Clone())
            .ToList();

        return Task.FromResult(new PagedResult<Book>
        {
            Items = pageItems,
            TotalCount = totalCount,
            Page = currentPage,
            PageSize = pageSize
        });
    }

    public Task<Book?> GetBookByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var book = _books.FirstOrDefault(b => b.Id == id)?.Clone();
        return Task.FromResult(book);
    }

    public Task<Book> CreateBookAsync(Book book, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(book);

        ValidateBookFields(book, excludeBookId: null);

        var categoryName = ResolveCategoryName(book.CategoryId);
        var now = DateTime.Now;
        var created = new Book
        {
            Id = book.Id == Guid.Empty ? Guid.NewGuid() : book.Id,
            Title = book.Title.Trim(),
            Authors = book.Authors.Trim(),
            Isbn = book.Isbn.Trim(),
            Publisher = string.IsNullOrWhiteSpace(book.Publisher) ? null : book.Publisher.Trim(),
            PublicationYear = book.PublicationYear,
            CategoryId = book.CategoryId,
            CategoryName = categoryName,
            Language = string.IsNullOrWhiteSpace(book.Language) ? "es" : book.Language.Trim(),
            Description = string.IsNullOrWhiteSpace(book.Description) ? null : book.Description.Trim(),
            CoverImageUrl = string.IsNullOrWhiteSpace(book.CoverImageUrl) ? null : book.CoverImageUrl.Trim(),
            TotalCopies = Math.Max(0, book.TotalCopies),
            AvailableCopies = Math.Clamp(book.AvailableCopies, 0, Math.Max(0, book.TotalCopies)),
            CreatedAt = now,
            UpdatedAt = now
        };

        _books.Add(created);
        return Task.FromResult(created.Clone());
    }

    public Task<Book> UpdateBookAsync(Book book, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(book);

        var existing = _books.FirstOrDefault(b => b.Id == book.Id)
            ?? throw new KeyNotFoundException("The requested book was not found in the catalog.");

        ValidateBookFields(book, excludeBookId: book.Id);

        existing.Title = book.Title.Trim();
        existing.Authors = book.Authors.Trim();
        existing.Isbn = book.Isbn.Trim();
        existing.Publisher = string.IsNullOrWhiteSpace(book.Publisher) ? null : book.Publisher.Trim();
        existing.PublicationYear = book.PublicationYear;
        existing.CategoryId = book.CategoryId;
        existing.CategoryName = ResolveCategoryName(book.CategoryId);
        existing.Language = string.IsNullOrWhiteSpace(book.Language) ? "es" : book.Language.Trim();
        existing.Description = string.IsNullOrWhiteSpace(book.Description) ? null : book.Description.Trim();
        existing.CoverImageUrl = string.IsNullOrWhiteSpace(book.CoverImageUrl) ? null : book.CoverImageUrl.Trim();
        existing.TotalCopies = Math.Max(0, book.TotalCopies);
        existing.AvailableCopies = Math.Clamp(book.AvailableCopies, 0, existing.TotalCopies);
        existing.UpdatedAt = DateTime.Now;

        return Task.FromResult(existing.Clone());
    }

    public Task DeleteBookAsync(Guid id, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var index = _books.FindIndex(b => b.Id == id);
        if (index < 0)
            throw new KeyNotFoundException("The selected book no longer exists in the catalog.");

        _books.RemoveAt(index);
        return Task.CompletedTask;
    }

    private void ValidateBookFields(Book book, Guid? excludeBookId)
    {
        if (string.IsNullOrWhiteSpace(book.Title))
            throw new ArgumentException("The book title is required.");
        if (string.IsNullOrWhiteSpace(book.Authors))
            throw new ArgumentException("The author or authors field is required.");
        if (string.IsNullOrWhiteSpace(book.Isbn))
            throw new ArgumentException("The ISBN is required.");

        var normalizedIsbn = book.Isbn.Trim();
        var duplicate = _books.Any(b =>
            b.Id != excludeBookId &&
            string.Equals(b.Isbn, normalizedIsbn, StringComparison.OrdinalIgnoreCase));
        if (duplicate)
            throw new InvalidOperationException($"Another book is already registered with ISBN \"{normalizedIsbn}\".");

        if (book.PublicationYear is < 0 or > 9999)
            throw new ArgumentException("The publication year must be between 0 and 9999.");

        if (!string.IsNullOrWhiteSpace(book.CoverImageUrl) &&
            (!Uri.TryCreate(book.CoverImageUrl.Trim(), UriKind.Absolute, out var uri) ||
             !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("The cover URL must begin with https://.");
        }
    }

    private string ResolveCategoryName(Guid? categoryId)
    {
        if (!categoryId.HasValue) return "Uncategorized";
        return _categories.FirstOrDefault(c => c.Id == categoryId.Value)?.Name ?? "Uncategorized";
    }

    private Book NewSeed(
        string title,
        string authors,
        string isbn,
        string publisher,
        int year,
        Guid categoryId,
        string language,
        int totalCopies,
        int availableCopies,
        string description,
        DateTime createdAt)
    {
        return new Book
        {
            Id = Guid.NewGuid(),
            Title = title,
            Authors = authors,
            Isbn = isbn,
            Publisher = publisher,
            PublicationYear = year,
            CategoryId = categoryId,
            CategoryName = ResolveCategoryName(categoryId),
            Language = language,
            TotalCopies = totalCopies,
            AvailableCopies = availableCopies,
            Description = description,
            CreatedAt = createdAt,
            UpdatedAt = createdAt
        };
    }
}
