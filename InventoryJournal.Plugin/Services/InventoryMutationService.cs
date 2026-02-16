using System;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using InventoryJournal.Plugin.Schema;

namespace InventoryJournal.Plugin.Services
{
    public sealed class InventoryMutationService
    {
        public void ProcessCreate(Entity journal, IOrganizationService service, ITracingService trace)
        {
            if (journal == null)
            {
                throw new InvalidPluginExecutionException("Inventory journal payload is missing.");
            }

            var productRef = journal.GetAttributeValue<EntityReference>(InventorySchema.InventoryJournalProduct)
                ?? throw new InvalidPluginExecutionException("Product is required.");

            var transactionTypeRef = journal.GetAttributeValue<EntityReference>(InventorySchema.InventoryJournalTransactionType)
                ?? throw new InvalidPluginExecutionException("Transaction Type is required.");

            var quantity = journal.GetAttributeValue<decimal?>(InventorySchema.InventoryJournalQuantity)
                ?? throw new InvalidPluginExecutionException("Quantity is required.");

            if (quantity <= 0)
            {
                throw new InvalidPluginExecutionException("Quantity must be a positive number greater than 0.");
            }

            var impact = GetInventoryImpact(service, transactionTypeRef.Id);
            var fromLocation = journal.GetAttributeValue<EntityReference>(InventorySchema.InventoryJournalFromLocation);
            var toLocation = journal.GetAttributeValue<EntityReference>(InventorySchema.InventoryJournalToLocation);

            switch (impact)
            {
                case InventoryImpact.Add:
                    EnsureLocation(toLocation, "To Location is required for Add transactions.");
                    ApplyAdd(journal, service, productRef, toLocation, quantity);
                    break;

                case InventoryImpact.Remove:
                    EnsureLocation(fromLocation, "From Location is required for Remove transactions.");
                    ApplyRemove(journal, service, productRef, fromLocation, quantity);
                    break;

                case InventoryImpact.Set:
                    var setLocation = toLocation ?? fromLocation;
                    EnsureLocation(setLocation, "A Location is required for Set transactions (From or To Location).");
                    ApplySet(journal, service, productRef, setLocation);
                    break;

                case InventoryImpact.Transfer:
                    EnsureLocation(fromLocation, "From Location is required for Transfer transactions.");
                    EnsureLocation(toLocation, "To Location is required for Transfer transactions.");
                    ApplyTransfer(journal, service, productRef, fromLocation, toLocation, quantity);
                    break;

                case InventoryImpact.None:
                    trace.Trace("Transaction impact is None. No inventory mutation executed.");
                    break;

                default:
                    throw new InvalidPluginExecutionException($"Unsupported inventory impact value: {impact}.");
            }
        }

        private static int GetInventoryImpact(IOrganizationService service, Guid transactionTypeId)
        {
            var transactionType = service.Retrieve(
                InventorySchema.TransactionTypeEntity,
                transactionTypeId,
                new ColumnSet(InventorySchema.TransactionTypeImpact));

            var impact = transactionType.GetAttributeValue<OptionSetValue>(InventorySchema.TransactionTypeImpact)
                ?? throw new InvalidPluginExecutionException("Transaction Type is missing Inventory Impact.");

            return impact.Value;
        }

        private static void ApplyAdd(
            Entity journal,
            IOrganizationService service,
            EntityReference product,
            EntityReference location,
            decimal quantity)
        {
            var inventory = GetOrCreateInventory(service, product, location, allowCreate: true);
            var current = inventory.GetAttributeValue<decimal?>(InventorySchema.InventoryQuantity) ?? 0m;
            var updated = current + quantity;

            journal[InventorySchema.InventoryJournalPreviousBalance] = current;
            journal[InventorySchema.InventoryJournalNewBalance] = updated;

            UpdateInventory(service, inventory.Id, updated);
        }

        private static void ApplyRemove(
            Entity journal,
            IOrganizationService service,
            EntityReference product,
            EntityReference location,
            decimal quantity)
        {
            var inventory = GetOrCreateInventory(service, product, location, allowCreate: false);
            var current = inventory.GetAttributeValue<decimal?>(InventorySchema.InventoryQuantity) ?? 0m;
            var updated = current - quantity;

            if (updated < 0)
            {
                throw new InvalidPluginExecutionException(
                    $"Insufficient inventory at location. Current quantity {current}, requested remove {quantity}.");
            }

            journal[InventorySchema.InventoryJournalPreviousBalance] = current;
            journal[InventorySchema.InventoryJournalNewBalance] = updated;

            UpdateInventory(service, inventory.Id, updated);
        }

        private static void ApplySet(
            Entity journal,
            IOrganizationService service,
            EntityReference product,
            EntityReference location)
        {
            var targetQuantity = journal.GetAttributeValue<decimal?>(InventorySchema.InventoryJournalSetQuantity)
                ?? throw new InvalidPluginExecutionException("Set Quantity is required for Set transactions.");

            if (targetQuantity < 0)
            {
                throw new InvalidPluginExecutionException("Set Quantity cannot be negative.");
            }

            var inventory = GetOrCreateInventory(service, product, location, allowCreate: true);
            var current = inventory.GetAttributeValue<decimal?>(InventorySchema.InventoryQuantity) ?? 0m;

            journal[InventorySchema.InventoryJournalPreviousBalance] = current;
            journal[InventorySchema.InventoryJournalNewBalance] = targetQuantity;

            UpdateInventory(service, inventory.Id, targetQuantity);
        }

        private static void ApplyTransfer(
            Entity journal,
            IOrganizationService service,
            EntityReference product,
            EntityReference fromLocation,
            EntityReference toLocation,
            decimal quantity)
        {
            var sourceInventory = GetOrCreateInventory(service, product, fromLocation, allowCreate: false);
            var sourceCurrent = sourceInventory.GetAttributeValue<decimal?>(InventorySchema.InventoryQuantity) ?? 0m;
            var sourceUpdated = sourceCurrent - quantity;

            if (sourceUpdated < 0)
            {
                throw new InvalidPluginExecutionException(
                    $"Insufficient inventory at source location. Current quantity {sourceCurrent}, requested transfer {quantity}.");
            }

            var destinationInventory = GetOrCreateInventory(service, product, toLocation, allowCreate: true);
            var destinationCurrent = destinationInventory.GetAttributeValue<decimal?>(InventorySchema.InventoryQuantity) ?? 0m;
            var destinationUpdated = destinationCurrent + quantity;

            journal[InventorySchema.InventoryJournalPreviousBalance] = sourceCurrent;
            journal[InventorySchema.InventoryJournalNewBalance] = sourceUpdated;

            UpdateInventory(service, sourceInventory.Id, sourceUpdated);
            UpdateInventory(service, destinationInventory.Id, destinationUpdated);
        }

        private static Entity GetOrCreateInventory(
            IOrganizationService service,
            EntityReference product,
            EntityReference location,
            bool allowCreate)
        {
            var query = new QueryExpression(InventorySchema.InventoryEntity)
            {
                ColumnSet = new ColumnSet(InventorySchema.InventoryId, InventorySchema.InventoryQuantity),
                TopCount = 2
            };

            query.Criteria.AddCondition(InventorySchema.InventoryProduct, ConditionOperator.Equal, product.Id);
            query.Criteria.AddCondition(InventorySchema.InventoryLocation, ConditionOperator.Equal, location.Id);

            var matches = service.RetrieveMultiple(query);

            if (matches.Entities.Count > 1)
            {
                throw new InvalidPluginExecutionException("Multiple inventory records exist for the same Product and Location.");
            }

            if (matches.Entities.Count == 1)
            {
                return matches.Entities[0];
            }

            if (!allowCreate)
            {
                throw new InvalidPluginExecutionException("No inventory record exists for the requested Product and Location.");
            }

            var newInventory = new Entity(InventorySchema.InventoryEntity);
            newInventory[InventorySchema.InventoryName] = "Inventory";
            newInventory[InventorySchema.InventoryProduct] = product;
            newInventory[InventorySchema.InventoryLocation] = location;
            newInventory[InventorySchema.InventoryQuantity] = 0m;
            newInventory[InventorySchema.InventoryLastAdjusted] = DateTime.UtcNow;

            var newId = service.Create(newInventory);
            return new Entity(InventorySchema.InventoryEntity, newId)
            {
                [InventorySchema.InventoryQuantity] = 0m
            };
        }

        private static void UpdateInventory(IOrganizationService service, Guid inventoryId, decimal quantity)
        {
            var update = new Entity(InventorySchema.InventoryEntity, inventoryId)
            {
                [InventorySchema.InventoryQuantity] = quantity,
                [InventorySchema.InventoryLastAdjusted] = DateTime.UtcNow
            };

            service.Update(update);
        }

        private static void EnsureLocation(EntityReference location, string errorMessage)
        {
            if (location == null)
            {
                throw new InvalidPluginExecutionException(errorMessage);
            }
        }
    }
}