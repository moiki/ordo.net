using Ordo.BuildingBlocks.Messaging.Abstractions;
using Ordo.Orders.Domain;

namespace Ordo.Orders.Application;

public sealed class CreateOrderHandler(
    IOrderRepository repository,
    IUnitOfWork unitOfWork,
    IIntegrationEventPublisher publisher,
    TimeProvider timeProvider) : ICommandHandler<CreateOrderCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(
        CreateOrderCommand command,
        CancellationToken cancellationToken)
    {
        Order order;
        try
        {
            OrderLine[] lines = command.Lines
                .Select(line => new OrderLine(line.ProductId, line.Quantity, line.UnitPriceMinor))
                .ToArray();

            order = Order.Place(
                Guid.CreateVersion7(),
                command.CustomerId,
                lines,
                command.Currency,
                timeProvider.GetUtcNow());
        }
        catch (ArgumentException exception)
        {
            return Result<Guid>.Failure(new Error("order.invalid", exception.Message));
        }

        await repository.AddAsync(order, cancellationToken);
        OrderPlaced placed = order.DomainEvents.OfType<OrderPlaced>().Single();

        // The outbox publisher only adds a row to the current DbContext. Publishing before the commit
        // makes the business change and the outbox row atomic (ADR 0008).
        await publisher.PublishAsync(OrderEventsMapper.ToOrderCreated(placed), cancellationToken);

        await unitOfWork.SaveChangesAsync(cancellationToken);
        order.ClearDomainEvents();
        return Result<Guid>.Success(order.Id);
    }
}
