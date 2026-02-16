using System;
using System.Collections.Generic;
using System.Linq;
using InventoryJournal.Plugin.Schema;
using InventoryJournal.Plugin.Services;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using Xunit;

namespace InventoryJournal.Plugin.Tests;

public class InventoryMutationServiceTests
{
    [Fact]
    public void Add_CreatesInventory_WhenMissing()
    {
        var service = new FakeOrganizationService();
        var transactionTypeId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var toLocationId = Guid.NewGuid();

        service.Upsert(CreateTransactionType(transactionTypeId, InventoryImpact.Add));

        var journal = CreateJournal(productId, transactionTypeId, quantity: 5m, fromLocationId: null, toLocationId: toLocationId);

        var sut = new InventoryMutationService();
        sut.ProcessCreate(journal, service, new NullTracingService());

        var inventory = service.GetAll(InventorySchema.InventoryEntity).Single();
        Assert.Equal(productId, inventory.GetAttributeValue<EntityReference>(InventorySchema.InventoryProduct).Id);
        Assert.Equal(toLocationId, inventory.GetAttributeValue<EntityReference>(InventorySchema.InventoryLocation).Id);
        Assert.Equal(5m, inventory.GetAttributeValue<decimal>(InventorySchema.InventoryQuantity));
        Assert.Equal(0m, journal.GetAttributeValue<decimal>(InventorySchema.InventoryJournalPreviousBalance));
        Assert.Equal(5m, journal.GetAttributeValue<decimal>(InventorySchema.InventoryJournalNewBalance));
    }

    [Fact]
    public void Remove_Throws_WhenQuantityWouldGoBelowZero()
    {
        var service = new FakeOrganizationService();
        var transactionTypeId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var fromLocationId = Guid.NewGuid();

        service.Upsert(CreateTransactionType(transactionTypeId, InventoryImpact.Remove));
        service.Upsert(CreateInventory(productId, fromLocationId, 2m));

        var journal = CreateJournal(productId, transactionTypeId, quantity: 3m, fromLocationId: fromLocationId, toLocationId: null);

        var sut = new InventoryMutationService();

        var ex = Assert.Throws<InvalidPluginExecutionException>(() => sut.ProcessCreate(journal, service, new NullTracingService()));

        Assert.Contains("Insufficient inventory", ex.Message);
    }

    [Fact]
    public void Transfer_Throws_WhenDestinationLocationMissing()
    {
        var service = new FakeOrganizationService();
        var transactionTypeId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var fromLocationId = Guid.NewGuid();

        service.Upsert(CreateTransactionType(transactionTypeId, InventoryImpact.Transfer));
        service.Upsert(CreateInventory(productId, fromLocationId, 10m));

        var journal = CreateJournal(productId, transactionTypeId, quantity: 1m, fromLocationId: fromLocationId, toLocationId: null);

        var sut = new InventoryMutationService();

        var ex = Assert.Throws<InvalidPluginExecutionException>(() => sut.ProcessCreate(journal, service, new NullTracingService()));
        Assert.Equal("To Location is required for Transfer transactions.", ex.Message);
    }

    [Fact]
    public void Set_UpdatesInventoryToSetQuantity()
    {
        var service = new FakeOrganizationService();
        var transactionTypeId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var locationId = Guid.NewGuid();

        service.Upsert(CreateTransactionType(transactionTypeId, InventoryImpact.Set));
        service.Upsert(CreateInventory(productId, locationId, 12m));

        var journal = CreateJournal(productId, transactionTypeId, quantity: 1m, fromLocationId: null, toLocationId: locationId, setQuantity: 4m);

        var sut = new InventoryMutationService();
        sut.ProcessCreate(journal, service, new NullTracingService());

        var inventory = service.GetAll(InventorySchema.InventoryEntity).Single();
        Assert.Equal(4m, inventory.GetAttributeValue<decimal>(InventorySchema.InventoryQuantity));
        Assert.Equal(12m, journal.GetAttributeValue<decimal>(InventorySchema.InventoryJournalPreviousBalance));
        Assert.Equal(4m, journal.GetAttributeValue<decimal>(InventorySchema.InventoryJournalNewBalance));
    }

    [Fact]
    public void Quantity_MustBePositive()
    {
        var service = new FakeOrganizationService();
        var transactionTypeId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var locationId = Guid.NewGuid();

        service.Upsert(CreateTransactionType(transactionTypeId, InventoryImpact.Add));
        var journal = CreateJournal(productId, transactionTypeId, quantity: 0m, fromLocationId: null, toLocationId: locationId);

        var sut = new InventoryMutationService();
        var ex = Assert.Throws<InvalidPluginExecutionException>(() => sut.ProcessCreate(journal, service, new NullTracingService()));

        Assert.Equal("Quantity must be a positive number greater than 0.", ex.Message);
    }

    private static Entity CreateJournal(
        Guid productId,
        Guid transactionTypeId,
        decimal quantity,
        Guid? fromLocationId,
        Guid? toLocationId,
        decimal? setQuantity = null)
    {
        var journal = new Entity(InventorySchema.InventoryJournalEntity)
        {
            [InventorySchema.InventoryJournalProduct] = new EntityReference("ope_product", productId),
            [InventorySchema.InventoryJournalTransactionType] = new EntityReference(InventorySchema.TransactionTypeEntity, transactionTypeId),
            [InventorySchema.InventoryJournalQuantity] = quantity,
        };

        if (fromLocationId.HasValue)
        {
            journal[InventorySchema.InventoryJournalFromLocation] = new EntityReference("ope_location", fromLocationId.Value);
        }

        if (toLocationId.HasValue)
        {
            journal[InventorySchema.InventoryJournalToLocation] = new EntityReference("ope_location", toLocationId.Value);
        }

        if (setQuantity.HasValue)
        {
            journal[InventorySchema.InventoryJournalSetQuantity] = setQuantity.Value;
        }

        return journal;
    }

    private static Entity CreateTransactionType(Guid id, int impact)
    {
        var entity = new Entity(InventorySchema.TransactionTypeEntity, id)
        {
            [InventorySchema.TransactionTypeImpact] = new OptionSetValue(impact)
        };

        return entity;
    }

    private static Entity CreateInventory(Guid productId, Guid locationId, decimal quantity)
    {
        var entity = new Entity(InventorySchema.InventoryEntity, Guid.NewGuid())
        {
            [InventorySchema.InventoryProduct] = new EntityReference("ope_product", productId),
            [InventorySchema.InventoryLocation] = new EntityReference("ope_location", locationId),
            [InventorySchema.InventoryQuantity] = quantity
        };

        return entity;
    }

    private sealed class NullTracingService : ITracingService
    {
        public void Trace(string format, params object[] args)
        {
        }
    }

    private sealed class FakeOrganizationService : IOrganizationService
    {
        private readonly Dictionary<string, Dictionary<Guid, Entity>> _store = new Dictionary<string, Dictionary<Guid, Entity>>(StringComparer.OrdinalIgnoreCase);

        public Guid Create(Entity entity)
        {
            var id = entity.Id == Guid.Empty ? Guid.NewGuid() : entity.Id;
            entity.Id = id;
            Upsert(entity);
            return id;
        }

        public Entity Retrieve(string entityName, Guid id, ColumnSet columnSet)
        {
            if (_store.TryGetValue(entityName, out var byId) && byId.TryGetValue(id, out var entity))
            {
                return Clone(entity);
            }

            throw new InvalidPluginExecutionException($"Entity {entityName}/{id} not found.");
        }

        public void Update(Entity entity)
        {
            if (!_store.TryGetValue(entity.LogicalName, out var byId) || !byId.TryGetValue(entity.Id, out var existing))
            {
                throw new InvalidPluginExecutionException($"Cannot update missing entity {entity.LogicalName}/{entity.Id}.");
            }

            foreach (var kvp in entity.Attributes)
            {
                existing[kvp.Key] = kvp.Value;
            }
        }

        public void Delete(string entityName, Guid id)
        {
            if (_store.TryGetValue(entityName, out var byId))
            {
                byId.Remove(id);
            }
        }

        public OrganizationResponse Execute(OrganizationRequest request)
        {
            throw new NotImplementedException();
        }

        public void Associate(string entityName, Guid entityId, Relationship relationship, EntityReferenceCollection relatedEntities)
        {
            throw new NotImplementedException();
        }

        public void Disassociate(string entityName, Guid entityId, Relationship relationship, EntityReferenceCollection relatedEntities)
        {
            throw new NotImplementedException();
        }

        public EntityCollection RetrieveMultiple(QueryBase query)
        {
            if (!(query is QueryExpression qe))
            {
                throw new NotImplementedException();
            }

            var results = GetAll(qe.EntityName)
                .Where(e => Matches(qe, e))
                .Take(qe.TopCount ?? int.MaxValue)
                .Select(Clone)
                .ToList();

            return new EntityCollection(results)
            {
                EntityName = qe.EntityName
            };
        }

        public void Upsert(Entity entity)
        {
            if (entity.Id == Guid.Empty)
            {
                entity.Id = Guid.NewGuid();
            }

            if (!_store.TryGetValue(entity.LogicalName, out var byId))
            {
                byId = new Dictionary<Guid, Entity>();
                _store[entity.LogicalName] = byId;
            }

            byId[entity.Id] = Clone(entity);
        }

        public IReadOnlyCollection<Entity> GetAll(string logicalName)
        {
            if (!_store.TryGetValue(logicalName, out var byId))
            {
                return Array.Empty<Entity>();
            }

            return byId.Values.Select(Clone).ToArray();
        }

        private static bool Matches(QueryExpression query, Entity entity)
        {
            foreach (var condition in query.Criteria.Conditions)
            {
                if (condition.Operator != ConditionOperator.Equal)
                {
                    throw new NotImplementedException("Only Equal conditions are supported by the fake service.");
                }

                var expected = condition.Values[0];
                if (!entity.Attributes.TryGetValue(condition.AttributeName, out var actual))
                {
                    return false;
                }

                if (actual is EntityReference actualRef && expected is Guid expectedGuid)
                {
                    if (actualRef.Id != expectedGuid)
                    {
                        return false;
                    }

                    continue;
                }

                if (!Equals(actual, expected))
                {
                    return false;
                }
            }

            return true;
        }

        private static Entity Clone(Entity entity)
        {
            var clone = new Entity(entity.LogicalName, entity.Id);
            foreach (var kvp in entity.Attributes)
            {
                clone[kvp.Key] = kvp.Value;
            }

            return clone;
        }
    }
}
