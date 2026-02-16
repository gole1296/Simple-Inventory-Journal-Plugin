using System;
using Microsoft.Xrm.Sdk;
using InventoryJournal.Plugin.Schema;
using InventoryJournal.Plugin.Services;

namespace InventoryJournal.Plugin.Plugins
{
    public sealed class InventoryJournalCreatePlugin : IPlugin
    {
        private readonly InventoryMutationService _mutationService;

        public InventoryJournalCreatePlugin()
            : this(new InventoryMutationService())
        {
        }

        internal InventoryJournalCreatePlugin(InventoryMutationService mutationService)
        {
            _mutationService = mutationService;
        }

        public void Execute(IServiceProvider serviceProvider)
        {
            var context = (IPluginExecutionContext)serviceProvider.GetService(typeof(IPluginExecutionContext));
            var tracingService = (ITracingService)serviceProvider.GetService(typeof(ITracingService));

            if (!string.Equals(context.MessageName, "Create", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(context.PrimaryEntityName, InventorySchema.InventoryJournalEntity, StringComparison.OrdinalIgnoreCase)
                || context.Stage != 20)
            {
                return;
            }

            if (!context.InputParameters.Contains("Target") || !(context.InputParameters["Target"] is Entity target))
            {
                throw new InvalidPluginExecutionException("Inventory journal target record is missing.");
            }

            var serviceFactory = (IOrganizationServiceFactory)serviceProvider.GetService(typeof(IOrganizationServiceFactory));
            var organizationService = serviceFactory.CreateOrganizationService(context.UserId);

            try
            {
                _mutationService.ProcessCreate(target, organizationService, tracingService);
            }
            catch (InvalidPluginExecutionException)
            {
                throw;
            }
            catch (Exception ex)
            {
                tracingService.Trace("InventoryJournalCreatePlugin exception: {0}", ex.ToString());
                throw new InvalidPluginExecutionException("Inventory journal processing failed.", ex);
            }
        }
    }
}