using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace AgingTool.Modules.Report;

/// <summary>
/// 精度页在 ClosedXML 写入表头和首行之后，用 Open XML 读写器流式追加其余行（ARCH §1.3 / §8）。
/// </summary>
internal static class AccuracySheetStreamer
{
    public const string SheetName = "定位精度记录";

    public static void AppendRows(string workbookPath, IReadOnlyList<AccuracySheetRow> rows)
    {
        if (rows.Count == 0)
        {
            return;
        }

        using var document = SpreadsheetDocument.Open(workbookPath, true);
        var workbookPart = document.WorkbookPart ?? throw new InvalidDataException("报表缺少工作簿。");
        var sheet = workbookPart.Workbook.Sheets?.Elements<Sheet>()
            .FirstOrDefault(item => item.Name == SheetName)
            ?? throw new InvalidDataException("报表缺少定位精度记录页。");
        var worksheetPart = (WorksheetPart)workbookPart.GetPartById(sheet.Id!);
        var replacement = workbookPart.AddNewPart<WorksheetPart>();

        var nextRow = 2;
        using (var reader = OpenXmlReader.Create(worksheetPart))
        using (var writer = OpenXmlWriter.Create(replacement))
        {
            while (reader.Read())
            {
                if (reader.ElementType == typeof(Row) && reader.IsStartElement)
                {
                    var row = (Row)reader.LoadCurrentElement()!;
                    if (row.RowIndex?.Value is { } index && index >= nextRow)
                    {
                        nextRow = (int)index + 1;
                    }

                    writer.WriteElement(row);
                    continue;
                }

                if (reader.ElementType == typeof(SheetData) && reader.IsEndElement)
                {
                    foreach (var item in rows)
                    {
                        writer.WriteElement(CreateRow(nextRow, item));
                        nextRow++;
                    }

                    writer.WriteEndElement();
                    continue;
                }

                if (reader.IsStartElement)
                {
                    writer.WriteStartElement(reader);
                }
                else if (reader.IsEndElement)
                {
                    writer.WriteEndElement();
                }
            }
        }

        var lastRow = nextRow - 1;
        sheet.Id = workbookPart.GetIdOfPart(replacement);
        workbookPart.DeletePart(worksheetPart);
        SetDimension(replacement, lastRow);
        workbookPart.Workbook.Save();
    }

    public static void UpdateDimension(string workbookPath, int lastRow)
    {
        using var document = SpreadsheetDocument.Open(workbookPath, true);
        var workbookPart = document.WorkbookPart ?? throw new InvalidDataException("报表缺少工作簿。");
        var sheet = workbookPart.Workbook.Sheets?.Elements<Sheet>()
            .FirstOrDefault(item => item.Name == SheetName)
            ?? throw new InvalidDataException("报表缺少定位精度记录页。");
        var worksheetPart = (WorksheetPart)workbookPart.GetPartById(sheet.Id!);
        SetDimension(worksheetPart, lastRow);
    }

    private static void SetDimension(WorksheetPart worksheetPart, int lastRow)
    {
        var dimension = worksheetPart.Worksheet.SheetDimension ?? worksheetPart.Worksheet.InsertAt(new SheetDimension(), 0);
        dimension.Reference = "A1:R" + lastRow.ToString(CultureInfo.InvariantCulture);
        worksheetPart.Worksheet.Save();
    }

    private static Row CreateRow(int rowIndex, AccuracySheetRow item)
    {
        var row = new Row { RowIndex = (uint)rowIndex };
        var column = 1;
        row.Append(NumberCell(column++, rowIndex, item.Index));
        row.Append(NumberCell(column++, rowIndex, item.Time.ToOADate()));
        row.Append(TextCell(column++, rowIndex, item.Shift));
        row.Append(NumberCell(column++, rowIndex, item.CompletedCycles));
        row.Append(NumberCell(column++, rowIndex, item.Cycle));
        row.Append(TextCell(column++, rowIndex, item.AxisGroup));
        row.Append(TextCell(column++, rowIndex, item.AxisName));
        row.Append(TextCell(column++, rowIndex, item.SpeedName));
        row.Append(NumberCell(column++, rowIndex, item.SpeedValue));
        row.Append(NumberCell(column++, rowIndex, item.AccTime));
        row.Append(NumberCell(column++, rowIndex, item.DecTime));
        row.Append(TextCell(column++, rowIndex, item.LoadStatus));
        row.Append(TextCell(column++, rowIndex, item.Target));
        row.Append(NumberCell(column++, rowIndex, item.TargetPos));
        row.Append(NumberCell(column++, rowIndex, item.ActualPos));
        row.Append(NumberCell(column++, rowIndex, item.Deviation));
        row.Append(NumberCell(column++, rowIndex, item.AccuracyTolerance));
        row.Append(TextCell(column, rowIndex, item.Result));
        return row;
    }

    private static Cell TextCell(int column, int row, string value) => new()
    {
        CellReference = ColumnName(column) + row.ToString(CultureInfo.InvariantCulture),
        DataType = CellValues.InlineString,
        InlineString = new InlineString(new Text(value)),
    };

    private static Cell NumberCell(int column, int row, double value) => new()
    {
        CellReference = ColumnName(column) + row.ToString(CultureInfo.InvariantCulture),
        DataType = CellValues.Number,
        CellValue = new CellValue(value.ToString(CultureInfo.InvariantCulture)),
    };

    private static Cell NumberCell(int column, int row, int value) =>
        NumberCell(column, row, (double)value);

    private static string ColumnName(int column)
    {
        var name = "";
        while (column > 0)
        {
            column--;
            name = (char)('A' + (column % 26)) + name;
            column /= 26;
        }

        return name;
    }
}

internal readonly record struct AccuracySheetRow(
    int Index,
    DateTime Time,
    string Shift,
    int CompletedCycles,
    int Cycle,
    string AxisGroup,
    string AxisName,
    string SpeedName,
    double SpeedValue,
    double AccTime,
    double DecTime,
    string LoadStatus,
    string Target,
    double TargetPos,
    double ActualPos,
    double Deviation,
    double AccuracyTolerance,
    string Result);
