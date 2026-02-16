# Simple Inventory Journal Plugin

## Project

- Plugin project: `InventoryJournal.Plugin/InventoryJournal.Plugin.csproj`
- Plugin class: `InventoryJournal.Plugin.Plugins.InventoryJournalCreatePlugin`

## What this plugin does

This plugin processes `ope_inventoryjournal` records on create and mutates `ope_inventory` quantities based on the selected transaction type's `ope_inventoryimpact` value:

- `Add (884680000)`: adds `ope_quantity` to `ope_to_location`
- `Remove (884680001)`: subtracts `ope_quantity` from `ope_from_location` (blocks below zero)
- `Set (884680002)`: sets inventory quantity to `ope_setquantity` at journal location
- `Transfer (884680003)`: subtracts from `ope_from_location` and adds to `ope_to_location`
- `None (884680004)`: no inventory mutation

## Validation rules implemented

- `ope_product` is required
- `ope_transaction_type` is required
- `ope_quantity` is required and must be `> 0`
- Transfer requires both `ope_from_location` and `ope_to_location`
- Remove requires `ope_from_location`
- Add requires `ope_to_location`
- Set requires at least one location (`ope_to_location` preferred, otherwise `ope_from_location`) and non-negative `ope_setquantity`
- Remove/Transfer source cannot drive inventory below `0`

## Inventory record handling

- For add/set/transfer destination: if no `ope_inventory` exists for `(ope_product, ope_location)`, a new record is created.
- For remove/transfer source: inventory must already exist.
- If multiple inventory records exist for the same `(ope_product, ope_location)`, plugin throws an error.

## Plugin registration

Register a single step for `InventoryJournalCreatePlugin`:

- Message: `Create`
- Primary table: `ope_inventoryjournal`
- Stage: `PreOperation` (20)
- Mode: `Synchronous`
- Execution order: `1`

## Local test and build commands

From workspace root:

- Run unit tests: `dotnet test .\\simple-inventory-journal-plugin.sln`
- Build plugin only: `dotnet build .\\InventoryJournal.Plugin\\InventoryJournal.Plugin.csproj -c Release -f net462`

Output assembly for registration:

- `InventoryJournal.Plugin\\bin\\Release\\net462\\InventoryJournal.Plugin.dll`

## Register in Dataverse (Plugin Registration Tool)

1. Open Plugin Registration Tool and connect to your Dataverse environment.
2. Select **Register** > **Register New Assembly**.
3. Assembly path: select `InventoryJournal.Plugin.dll` from the release output path above.
4. Isolation Mode: `Sandbox`.
5. Location: `Database`.
6. After assembly upload, register this step on class `InventoryJournal.Plugin.Plugins.InventoryJournalCreatePlugin`:
	- Message: `Create`
	- Primary Entity: `ope_inventoryjournal`
	- Pipeline Stage of Execution: `PreOperation`
	- Execution Mode: `Synchronous`
	- Run in User's Context: `Calling User`
	- Filtering Attributes: leave blank for create
	- Execution Order: `1`
7. Save the step and test by creating journal records in your app/model-driven UI.

## Post-registration smoke tests

- Add with missing destination inventory should create `ope_inventory` row and set quantity.
- Remove beyond available quantity should fail create with plugin error.
- Transfer with missing `ope_from_location` or `ope_to_location` should fail create.
- Set should apply `ope_setquantity` exactly to inventory at journal location.

## Notes

- Built for Dataverse server-side plugin runtime using `Microsoft.CrmSdk.CoreAssemblies`.
- Journal fields `ope_previous_balance` and `ope_new_balance` are populated for impacted source/destination path in each operation.
