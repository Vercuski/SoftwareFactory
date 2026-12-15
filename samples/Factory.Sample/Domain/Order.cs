using Vercuski.BuildingBlocks.Domain;

namespace Factory.Sample.Domain;

/// <summary>An order for a quantity of one product.</summary>
public sealed class Order : Entity<int>
{
    private Order(int id, string sku, int quantity)
    {
        Id = id;
        Sku = sku;
        Quantity = quantity;
    }

    /// <summary>Gets the product's stock-keeping unit.</summary>
    public string Sku { get; }

    /// <summary>Gets how many were ordered.</summary>
    public int Quantity { get; }

    /// <summary>Creates an order.</summary>
    public static Order Create(int id, string sku, int quantity) => new(id, sku, quantity);
}
