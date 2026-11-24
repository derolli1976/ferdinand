using Ferdinand.App.ViewModels;
using Ferdinand.Core.Model;
using Ferdinand.TestSupport;

namespace Ferdinand.App.Tests;

/// <summary>Positionen in der Rechnungsmaske ein- und ausblenden (höchstens drei), entfernen und nachrücken.</summary>
public sealed class InvoiceLinesUiTests : AppTestContext
{
    private static void Fill(LineViewModel line, string name, string qty = "1", string price = "10")
    {
        line.Name = name;
        line.Quantity = qty;
        line.Price = price;
    }

    [Fact]
    public void NewInvoice_ShowsOneLine_MoreCanBeAdded_UpToThree()
    {
        var vm = new InvoiceEditorViewModel(Services, Ui);
        Assert.Equal([true, false, false], vm.Lines.Select(l => l.IsShown));
        Assert.True(vm.CanAddLine);

        vm.AddLineCommand.Execute(null);
        vm.AddLineCommand.Execute(null);
        Assert.All(vm.Lines, l => Assert.True(l.IsShown));
        Assert.False(vm.CanAddLine);
        vm.AddLineCommand.Execute(null); // nichts passiert
        Assert.False(vm.IsDirty);        // Einblenden allein ist keine Änderung
    }

    [Fact]
    public void RemoveMiddleLine_NextLineMovesUp_LastIsHiddenAndEmpty()
    {
        var vm = new InvoiceEditorViewModel(Services, Ui);
        vm.AddLineCommand.Execute(null);
        vm.AddLineCommand.Execute(null);
        Fill(vm.Lines[0], "Eins");
        Fill(vm.Lines[1], "Zwei");
        Fill(vm.Lines[2], "Drei", "2", "abc"); // auch ungültige Eingaben rücken unverändert nach
        vm.Lines[2].TaxCategory = TaxCategory.E;
        vm.Lines[2].ExemptionReason = "Eigener Grund";

        vm.RemoveLineCommand.Execute(vm.Lines[1]);

        Assert.Equal("Drei", vm.Lines[1].Name);
        Assert.Equal("abc", vm.Lines[1].Price);
        Assert.Equal(TaxCategory.E, vm.Lines[1].TaxCategory);
        Assert.Equal("Eigener Grund", vm.Lines[1].ExemptionReason);
        Assert.False(vm.Lines[2].IsShown);
        Assert.True(vm.Lines[2].IsEmpty);
        Assert.True(vm.CanAddLine);
        Assert.True(vm.IsDirty);
        Assert.Contains(vm.Issues, i => i.StartsWith("Position 2: Einzelpreis"));
    }

    [Fact]
    public void FirstLine_CannotBeRemoved()
    {
        var vm = new InvoiceEditorViewModel(Services, Ui);
        Fill(vm.Lines[0], "Eins");
        vm.RemoveLineCommand.Execute(vm.Lines[0]);
        Assert.True(vm.Lines[0].IsShown);
        Assert.Equal("Eins", vm.Lines[0].Name);
    }

    [Fact]
    public void OpenedDraft_ShowsAsManyLinesAsItHas()
    {
        var two = Samples.Invoice("RE-2", Samples.Line("a", 1, "STK", 1m), Samples.Line("b", 1, "STK", 2m)) with { SenderId = SenderId };
        var vm = new InvoiceEditorViewModel(Services, Ui, Services.Invoices.Get(Services.Invoices.CreateDraft(two)));
        Assert.Equal([true, true, false], vm.Lines.Select(l => l.IsShown));
        Assert.True(vm.CanAddLine);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void Cancellation_CannotAddOrRemoveLines()
    {
        var id = Services.Invoices.CreateDraft(Samples.All().First().Invoice with { SenderId = SenderId, Number = "RE-S" });
        Assert.True(Services.Workflow.Finalize(id).Success);
        var storno = Services.Invoices.CreateCorrection(id, DateOnly.FromDateTime(DateTime.Today), cancellation: true);
        var vm = new InvoiceEditorViewModel(Services, Ui, Services.Invoices.Get(storno));

        var count = vm.Lines.Count(l => l.IsShown);
        Assert.False(vm.CanAddLine);
        vm.AddLineCommand.Execute(null);
        vm.RemoveLineCommand.Execute(vm.Lines[count - 1]);
        Assert.Equal(count, vm.Lines.Count(l => l.IsShown));
    }
}
