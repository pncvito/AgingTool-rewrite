using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace AgingTool.Modules.Report;

/// <summary>
/// 精度页在 ClosedXML 写入表头和首行之后，用 Open XML 读写器流式追加其余行（ARCH §1.3 / §8）。
/// 流式行沿用第 2 行各列的样式索引，日期和小数格式才不会丢。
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
        var styles = new uint?[19];
        var lastRow = 2 + rows.Count;
        var wroteDimension = false;
        var dimension = new SheetDimension
        {
            Reference = "A1:R" + lastRow.ToString(CultureInfo.InvariantCulture),
        };
        using (var reader = OpenXmlReader.Create(worksheetPart))
        using (var writer = OpenXmlWriter.Create(replacement))
        {
            while (reader.Read())
            {
                if (reader.ElementType == typeof(Row) && reader.IsStartElement)
                {
                    var row = (Row)reader.LoadCurrentElement()!;
                    if (row.RowIndex?.Value == 2)
                    {
                        CaptureStyles(row, styles);
                    }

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
                        writer.WriteElement(CreateRow(nextRow, item, styles));
                        nextRow++;
                    }

                    writer.WriteEndElement();
                    continue;
                }

                if (reader.ElementType == typeof(SheetDimension) && reader.IsStartElement)
                {
                    reader.LoadCurrentElement();
                    if (!wroteDimension)
                    {
                        writer.WriteElement(dimension);
                        wroteDimension = true;
                    }

                    continue;
                }

                if (!wroteDimension
                    && reader.IsStartElement
                    && IsDimensionAnchor(reader.ElementType))
                {
                    writer.WriteElement(dimension);
                    wroteDimension = true;
                }

                if (reader.IsStartElement)
                {
                    writer.WriteStartElement(reader);
                }
                else if (reader.IsEndElement)
                {
                    writer.WriteEndElement();
                    if (!wroteDimension && reader.ElementType == typeof(SheetProperties))
                    {
                        writer.WriteElement(dimension);
                        wroteDimension = true;
                    }
                }
            }
        }

        sheet.Id = workbookPart.GetIdOfPart(replacement);
        workbookPart.DeletePart(worksheetPart);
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
        var worksheet = worksheetPart.Worksheet;
        if (worksheet.SheetDimension is { } existing)
        {
            existing.Reference = "A1:R" + lastRow.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            var dimension = new SheetDimension
            {
                Reference = "A1:R" + lastRow.ToString(CultureInfo.InvariantCulture),
            };
            if (worksheet.SheetProperties is { } properties)
            {
                worksheet.InsertAfter(dimension, properties);
            }
            else if (worksheet.SheetViews is { } views)
            {
                worksheet.InsertBefore(dimension, views);
            }
            else if (worksheet.SheetFormatProperties is { } format)
            {
                worksheet.InsertBefore(dimension, format);
            }
            else if (worksheet.Elements<Columns>().FirstOrDefault() is { } columns)
            {
                worksheet.InsertBefore(dimension, columns);
            }
            else if (worksheet.GetFirstChild<SheetData>() is { } data)
            {
                worksheet.InsertBefore(dimension, data);
            }
            else
            {
                worksheet.Append(dimension);
            }
        }

        worksheet.Save();
    }

    private static bool IsDimensionAnchor(Type elementType) =>
        elementType == typeof(SheetViews)
        || elementType == typeof(SheetFormatProperties)
        || elementType == typeof(Columns)
        || elementType == typeof(SheetData);

    private static void CaptureStyles(Row row, uint?[] styles)
    {
        foreach (var cell in row.Elements<Cell>())
        {
            var column = ColumnIndex(cell.CellReference?.Value);
            if (column is >= 1 and <= 18 && cell.StyleIndex?.Value is { } style)
            {
                styles[column] = style;
            }
        }
    }

    private static Row CreateRow(int rowIndex, AccuracySheetRow item, uint?[] styles)
    {
        var row = new Row { RowIndex = (uint)rowIndex };
        var column = 1;
        row.Append(NumberCell(column++, rowIndex, item.Index, styles));
        row.Append(NumberCell(column++, rowIndex, item.Time.ToOADate(), styles));
        row.Append(TextCell(column++, rowIndex, item.Shift, styles));
        row.Append(NumberCell(column++, rowIndex, item.CompletedCycles, styles));
        row.Append(NumberCell(column++, rowIndex, item.Cycle, styles));
        row.Append(TextCell(column++, rowIndex, item.AxisGroup, styles));
        row.Append(TextCell(column++, rowIndex, item.AxisName, styles));
        row.Append(TextCell(column++, rowIndex, item.SpeedName, styles));
        row.Append(NumberCell(column++, rowIndex, item.SpeedValue, styles));
        row.Append(NumberCell(column++, rowIndex, item.AccTime, styles));
        row.Append(NumberCell(column++, rowIndex, item.DecTime, styles));
        row.Append(TextCell(column++, rowIndex, item.LoadStatus, styles));
        row.Append(TextCell(column++, rowIndex, item.Target, styles));
        row.Append(NumberCell(column++, rowIndex, item.TargetPos, styles));
        row.Append(NumberCell(column++, rowIndex, item.ActualPos, styles));
        row.Append(NumberCell(column++, rowIndex, item.Deviation, styles));
        row.Append(NumberCell(column++, rowIndex, item.AccuracyTolerance, styles));
        row.Append(TextCell(column, rowIndex, item.Result, styles));
        return row;
    }

    private static Cell TextCell(int column, int row, string value, uint?[] styles)
    {
        var cell = new Cell
        {
            CellReference = ColumnName(column) + row.ToString(CultureInfo.InvariantCulture),
            DataType = CellValues.InlineString,
            InlineString = new InlineString(new Text(value)),
        };
        ApplyStyle(cell, column, styles);
        return cell;
    }

    private static Cell NumberCell(int column, int row, double value, uint?[] styles)
    {
        var cell = new Cell
        {
            CellReference = ColumnName(column) + row.ToString(CultureInfo.InvariantCulture),
            DataType = CellValues.Number,
            CellValue = new CellValue(value.ToString(CultureInfo.InvariantCulture)),
        };
        ApplyStyle(cell, column, styles);
        return cell;
    }

    private static Cell NumberCell(int column, int row, int value, uint?[] styles) =>
        NumberCell(column, row, (double)value, styles);

    private static void ApplyStyle(Cell cell, int column, uint?[] styles)
    {
        if (styles[column] is { } style)
        {
            cell.StyleIndex = style;
        }
    }

    private static int ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference))
        {
            return 0;
        }

        var column = 0;
        foreach (var character in reference)
        {
            if (character is < 'A' or > 'Z')
            {
                break;
            }

            column = (column * 26) + (character - 'A' + 1);
        }

        return column;
    }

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
