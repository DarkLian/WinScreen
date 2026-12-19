namespace WinScreen.Tests.Support;

// Every row of a menu and of its submenus, in the order they show.
internal static class MenuWalk
{
    internal static IEnumerable<ToolStripItem> All(ToolStripItemCollection items) => items.Cast<ToolStripItem>()
        .SelectMany(item => new[] { item }.Concat(item is ToolStripMenuItem parent ? All(parent.DropDownItems) : []));

    internal static ToolStripMenuItem Item(ToolStrip menu, string text) =>
        All(menu.Items).OfType<ToolStripMenuItem>().Single(item => item.Name != "inputStatus" && item.Text == text);
}
