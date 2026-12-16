using DbcWorkbench.Core.Excel;
using DbcWorkbench.Core.Maintenance;
using EasyDbc.Models;
using EasyUDE;
using NPOI.SS.Util;
using NPOI.XSSF.UserModel;

namespace DbcWorkbench.Core.Tests;

public sealed class OemExcelMappingTests
{
    [Test]
    public void TemplateJson_RoundTripsCleanly()
    {
        string json = OemExcelMappingTemplate.ToJson(OemExcelMappingCatalog.ChineseOemFlat);
        OemExcelMappingTemplate parsed = OemExcelMappingTemplate.FromJson(json);

        Assert.Multiple(() =>
        {
            Assert.That(parsed.Id, Is.EqualTo(OemExcelMappingCatalog.ChineseOemFlat.Id));
            Assert.That(parsed.Columns["MessageName"], Is.EqualTo(OemExcelMappingCatalog.ChineseOemFlat.Columns["MessageName"]));
        });
    }

    [Test]
    public void ConvertExcelToDbc_WithChineseOemTemplate_ImportsMergedCellsAndProducesValidDbc()
    {
        string tempDir = Path.Combine(
            TestContext.CurrentContext.WorkDirectory,
            $"oem-excel-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string excelPath = Path.Combine(tempDir, "oem_matrix.xlsx");
        string dbcPath = Path.Combine(tempDir, "oem_matrix.dbc");

        try
        {
            using (var wb = new XSSFWorkbook())
            {
                var sheet = wb.CreateSheet("Matrix");
                var header = sheet.CreateRow(0);
                string[] cols = { "报文名称", "报文ID", "长度", "周期", "发送节点", "信号名称", "起始位", "位长", "字节序", "数据类型", "精度", "偏移量", "单位", "接收节点", "值描述" };
                for (int i = 0; i < cols.Length; i++)
                    header.CreateCell(i).SetCellValue(cols[i]);

                var r1 = sheet.CreateRow(1);
                r1.CreateCell(0).SetCellValue("VCU_Status");
                r1.CreateCell(1).SetCellValue("0x100");
                r1.CreateCell(2).SetCellValue("8");
                r1.CreateCell(3).SetCellValue("20");
                r1.CreateCell(4).SetCellValue("VCU");
                r1.CreateCell(5).SetCellValue("VehicleSpeed");
                r1.CreateCell(6).SetCellValue("0");
                r1.CreateCell(7).SetCellValue("16");
                r1.CreateCell(8).SetCellValue("Intel");
                r1.CreateCell(9).SetCellValue("Unsigned");
                r1.CreateCell(10).SetCellValue("0.01");
                r1.CreateCell(11).SetCellValue("0");
                r1.CreateCell(12).SetCellValue("km/h");
                r1.CreateCell(13).SetCellValue("IC, BMS");
                r1.CreateCell(14).SetCellValue("");

                var r2 = sheet.CreateRow(2);
                r2.CreateCell(5).SetCellValue("ReadyFlag");
                r2.CreateCell(6).SetCellValue("16");
                r2.CreateCell(7).SetCellValue("1");
                r2.CreateCell(8).SetCellValue("Intel");
                r2.CreateCell(9).SetCellValue("Unsigned");
                r2.CreateCell(10).SetCellValue("1");
                r2.CreateCell(11).SetCellValue("0");
                r2.CreateCell(12).SetCellValue("");
                r2.CreateCell(13).SetCellValue("IC");
                r2.CreateCell(14).SetCellValue("0 = NotReady\n1 = Ready");

                sheet.AddMergedRegion(new CellRangeAddress(1, 2, 0, 0));
                sheet.AddMergedRegion(new CellRangeAddress(1, 2, 1, 1));

                using var fs = new FileStream(excelPath, FileMode.Create, FileAccess.Write);
                wb.Write(fs);
            }

            var service = new FileConversionService();
            // Standard mode must still reject non-workbench Excel
            Assert.Throws<InvalidDataException>(() => service.ConvertExcelToDbc(excelPath, dbcPath, TargetEncoding.UTF_8));

            FileConversionResult result = service.ConvertExcelToDbc(
                excelPath,
                dbcPath,
                TargetEncoding.UTF_8,
                OemExcelMappingCatalog.ChineseOemFlat);

            Dbc parsed = StrictDbcParser.ParsePath(dbcPath);
            Message msg = parsed.Messages.Single();
            Assert.Multiple(() =>
            {
                Assert.That(result.MessageCount, Is.EqualTo(1));
                Assert.That(result.SignalCount, Is.EqualTo(2));
                Assert.That(msg.Name, Is.EqualTo("VCU_Status"));
                Assert.That(msg.Signals.Select(s => s.Name), Is.EqualTo(new[] { "VehicleSpeed", "ReadyFlag" }));
                Assert.That(msg.Signals[1].ValueTableMap[1], Is.EqualTo("Ready"));
            });
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
