using Factory.Sample.Domain;

namespace Factory.Sample.Application.Abstractions;

/// <summary>The write-side port that command handlers depend on.</summary>
public interface ICommandDbContext
{
    /// <summary>Adds an order and returns its id.</summary>
    int Add(string sku, int quantity);
}

/// <summary>The read-side port that query handlers depend on.</summary>
public interface IQueryDbContext
{
    /// <summary>Finds an order by id.</summary>
    Order? Find(int id);
}
