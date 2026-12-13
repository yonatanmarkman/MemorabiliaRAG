using ClosedXML.Excel;
using MemorabiliaRAG.Core.Data;
using MemorabiliaRAG.Core.Models;

namespace MemorabiliaRAG.Core.Tests.Data;

public class ExcelItemLoaderTests : IDisposable
{
    private readonly string _filePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.xlsx");

    public void Dispose()
    {
        if (File.Exists(_filePath))
            File.Delete(_filePath);
    }

    private void WriteWorkbook(Action<IXLWorksheet> fillRows)
    {
        using XLWorkbook workbook = new XLWorkbook();
        IXLWorksheet sheet = workbook.Worksheets.Add("Main Sheet");

        sheet.Cell(1, 1).Value = "Item";
        sheet.Cell(1, 2).Value = "Obtained at";
        sheet.Cell(1, 3).Value = "Date";
        sheet.Cell(1, 4).Value = "Notes";

        fillRows(sheet);
        workbook.SaveAs(_filePath);
    }

    [Fact]
    public void Load_ReadsFullRow_WithExactDate()
    {
        WriteWorkbook(sheet =>
        {
            sheet.Cell(2, 1).Value = "Fear Factory - Obsolete signed CD.";
            sheet.Cell(2, 2).Value = "Meet & Greet";
            sheet.Cell(2, 3).Value = new DateTime(2019, 6, 14);
            sheet.Cell(2, 4).Value = "Signed by the whole band";
        });

        List<MemorabiliaItem> items = new ExcelItemLoader().Load(_filePath);

        MemorabiliaItem item = Assert.Single(items);
        Assert.Equal("1", item.Id);
        Assert.Equal("Fear Factory - Obsolete signed CD", item.ItemDescription); // periods are stripped
        Assert.Equal("Meet & Greet", item.ItemSource);
        Assert.Equal(new DateOnly(2019, 6, 14), item.DateObtained);
        Assert.Null(item.YearObtained);
        Assert.Equal("Signed by the whole band", item.Notes);
    }

    [Fact]
    public void Load_ReadsBareYear_AndLeavesEmptyCellsNull()
    {
        WriteWorkbook(sheet =>
        {
            sheet.Cell(2, 1).Value = "Slayer - Reign in Blood signed LP";
            sheet.Cell(2, 3).Value = 2016;
        });

        List<MemorabiliaItem> items = new ExcelItemLoader().Load(_filePath);

        MemorabiliaItem item = Assert.Single(items);
        Assert.Equal(2016, item.YearObtained);
        Assert.Null(item.DateObtained);
        Assert.Null(item.ItemSource);
        Assert.Null(item.Notes);
    }

    [Fact]
    public void Load_SkipsRowsWithoutDescription_AndKeepsIdsSequential()
    {
        WriteWorkbook(sheet =>
        {
            sheet.Cell(2, 1).Value = "First item";
            sheet.Cell(3, 2).Value = "eBay"; // no description: skipped
            sheet.Cell(4, 1).Value = "Second item";
        });

        List<MemorabiliaItem> items = new ExcelItemLoader().Load(_filePath);

        Assert.Equal(["1", "2"], items.Select(i => i.Id));
        Assert.Equal(["First item", "Second item"], items.Select(i => i.ItemDescription));
    }
}
