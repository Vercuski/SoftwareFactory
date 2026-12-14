using Vercuski.BuildingBlocks.Domain;

namespace Vercuski.BuildingBlocks.Tests;

internal sealed class EntityTests
{
    [Test]
    public void Entity_with_an_id_can_assign_it_and_is_an_entity()
    {
        var id = Guid.NewGuid();

        var order = Order.Create(id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(order.Id, Is.EqualTo(id));
            Assert.That(order, Is.InstanceOf<Entity>());
            Assert.That(order, Is.InstanceOf<IEntity>());
        }
    }

    private sealed class Order : Entity<Guid>
    {
        public static Order Create(Guid id) => new() { Id = id };
    }
}
