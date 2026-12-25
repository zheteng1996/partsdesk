using Inventory;

// Remove the v4 tables from a synthetic fixture before setting its older user_version.
internal static class LegacyAl26Fixture {
 internal static void RemoveTables(InventoryStore store) {
  foreach (var table in new[] { "al26_command", "al26_line", "al26_item", "al26_batch", "al26_order", "al26_cabinet" })
   store.Execute("DROP TABLE " + table);
 }
}
