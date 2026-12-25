using System.Globalization;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using NMSE.Data;
using NMSE.Models;
using NMSE.UI.Avalonia.Controls;
using NMSE.UI.Avalonia.Panels.BasesStorage;
using NMSE.UI.Avalonia.Panels.Catalogue;
using NMSE.UI.Avalonia.Panels.Starships;
using Xunit;

namespace NMSE.Avalonia.Tests;

public sealed class HolidayPortTests
{
    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static void Click(Button button)
    {
        Assert.True(button.IsEnabled);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    [AvaloniaFact]
    public void NewShip_FillsEmptySlotsAndPreservesPrimaryAndPendingEdits()
    {
        var save = JsonObject.Parse("""
            {"PlayerStateData":{"PrimaryShip":1,"ShipUsesLegacyColours":[true,true],"ShipOwnership":[
              {"Resource":{"Seed":[false,"0x0"]}},{"Resource":{"Seed":[false,"0x0"]}}
            ]}}
            """);
        var player = save.GetObject("PlayerStateData")!;
        var ships = player.GetArray("ShipOwnership")!;
        var panel = new StarshipPanel();
        var add = Field<Button>(panel, "_newShip");
        Assert.False(add.IsEnabled);
        panel.LoadData(save);
        int changes = 0;
        panel.DataModified += (_, _) => changes++;

        Click(add);
        Assert.Equal(1, changes);
        Assert.Equal(0, panel.SelectedShipDataIndex);
        Assert.Equal(0, player.GetInt("PrimaryShip"));
        Assert.False(player.GetArray("ShipUsesLegacyColours")!.GetBool(0));
        Assert.True(ships.GetObject(0).GetObject("Resource")!.GetArray("Seed")!.GetBool(0));
        Field<TextBox>(panel, "_name").Text = "First shuttle";
        Click(add);
        Assert.Equal(1, panel.SelectedShipDataIndex);
        Assert.False(add.IsEnabled);
        panel.SaveData(save);
        Assert.Equal(0, player.GetInt("PrimaryShip"));
        Assert.Equal("First shuttle", ships.GetObject(0).GetString("Name"));
        Assert.Equal("", ships.GetObject(1).GetString("Name"));
        Assert.NotSame(ships.GetObject(0).GetObject("Inventory"), ships.GetObject(1).GetObject("Inventory"));
        panel.LoadData(JsonObject.Parse("""{"PlayerStateData":{}}"""));
        Assert.False(add.IsEnabled);
    }

    [AvaloniaFact]
    public async Task ShipImport_CommitsOtherShipButNeverReplaysOldControlsOverReplacement()
    {
        var save = JsonObject.Parse("""
            {"PlayerStateData":{"PrimaryShip":0,"ShipOwnership":[
              {"Resource":{"Seed":[false,"0x0"]}},{"Resource":{"Seed":[false,"0x0"]}}
            ]}}
            """);
        var ships = save.GetObject("PlayerStateData")!.GetArray("ShipOwnership")!;
        var panel = new StarshipPanel { ConfirmAsync = (_, _) => Task.FromResult(true) };
        panel.LoadData(save);
        var add = Field<Button>(panel, "_newShip");
        Click(add);
        var imported = ships.GetObject(0).DeepClone();
        panel.ImportShipDataAsync = _ => Task.FromResult<StarshipImportPayload?>(new(imported));
        var name = Field<TextBox>(panel, "_name");
        name.Text = "Edited original";
        imported.Set("Name", "Imported");
        Assert.True(await panel.ImportShipAsync());
        Assert.Equal("Edited original", ships.GetObject(0).GetString("Name"));
        Assert.Equal("Imported", name.Text);
        Assert.False(add.IsEnabled);

        name.Text = "Stale edit";
        imported.Set("Name", "Replacement");
        Assert.True(await panel.ImportShipAsync());
        panel.SaveData(save);
        Assert.Equal("Replacement", name.Text);
        Assert.Equal("Replacement", ships.GetObject(1).GetString("Name"));
        Assert.True(await panel.DeleteSelectedAsync());
        Assert.True(add.IsEnabled);
    }

    [AvaloniaFact]
    public void ObjectSort_OrdersBothWaysAndTracksSelectedBasesAcrossTies()
    {
        var save = JsonObject.Parse("""
            {"PlayerStateData":{"PersistentPlayerBases":[
              {"Name":"Large","BaseVersion":3,"BaseType":{"PersistentBaseTypes":"HomePlanetBase"},"Objects":[{"ObjectID":"^A"}]},
              {"Name":"First","BaseVersion":3,"BaseType":{"PersistentBaseTypes":"HomePlanetBase"},"Objects":[]},
              {"Name":"Second","BaseVersion":3,"BaseType":{"PersistentBaseTypes":"HomePlanetBase"},"Objects":[]}
            ]}}
            """);
        var bases = save.GetObject("PlayerStateData")!.GetArray("PersistentPlayerBases")!;
        var panel = new BasesEditorPanel();
        panel.LoadData(save);
        var list = Field<ListBox>(panel, "_baseList");
        list.SelectedItems!.Add(list.Items[1]);
        int changes = 0;
        panel.DataModified += (_, _) => changes++;
        Click(Field<Button>(panel, "_sortObjectsAsc"));
        Assert.Equal(["First", "Second", "Large"], Enumerable.Range(0, 3).Select(i => bases.GetObject(i).GetString("Name")));
        Assert.Equal(2, list.SelectedItems.Count);
        Assert.Contains(list.Items[0], list.SelectedItems.Cast<object>());
        Assert.Contains(list.Items[2], list.SelectedItems.Cast<object>());
        Click(Field<Button>(panel, "_sortObjectsDesc"));
        Assert.Equal(["Large", "First", "Second"], Enumerable.Range(0, 3).Select(i => bases.GetObject(i).GetString("Name")));
        Assert.Equal(2, changes);
    }

    [AvaloniaFact]
    public void NumericEditor_NormalisesDecimalsAndRejectsNonFiniteEdits()
    {
        var editor = new InvariantNumericTextBox { Text = "+.50000" };
        Assert.True(editor.TryCommit());
        Assert.Equal("0.50000", editor.DisplayText);
        editor.Text = "NaN";
        Assert.False(editor.TryCommit());
        Assert.Equal(0.5, editor.NumericValue);
        editor.Text = "2";
        Assert.True(editor.TryCommit());
        Assert.Equal("2.0", editor.DisplayText);

        editor = new InvariantNumericTextBox { PreserveIntegerText = true, Text = "9007199254740993" };
        Assert.True(editor.TryCommit());
        Assert.Equal("9007199254740993", editor.DisplayText);
    }

    [AvaloniaFact]
    public void LargestCatch_SavesLocalisedNumbersAndIgnoresNonFiniteInput()
    {
        var save = JsonObject.Parse("""
            {"PlayerStateData":{"FishingRecord":{"ProductList":["^F1","^F2","^F3"],"LargestCatchList":[1.0,2.0,3.0]}}}
            """);
        var panel = new CataloguePanel(new GameItemDatabase(), new RecipeDatabase(), new WordDatabase(), null);
        panel.LoadData(save);
        var rows = Field<IList<CatalogueFishRow>>(panel, "_fishRows");
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            rows[0].LargestCatch = "1,5";
            rows[1].LargestCatch = ".6250";
            rows[2].LargestCatch = "Infinity";
        }
        finally { CultureInfo.CurrentCulture = previous; }
        Assert.Equal("3.0", rows[2].LargestCatch);
        panel.SaveData(save);

        var record = JsonObject.Parse(save.ToString()).GetObject("PlayerStateData")!.GetObject("FishingRecord")!;
        var largest = record.GetArray("LargestCatchList")!;
        Assert.Equal("1.5", largest.GetDoubleText(0));
        Assert.Equal("0.6250", largest.GetDoubleText(1));
        Assert.Equal("3.0", largest.GetDoubleText(2));
    }
}
