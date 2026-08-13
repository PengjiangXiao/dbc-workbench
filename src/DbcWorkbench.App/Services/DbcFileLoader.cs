using System.IO;
using DbcWorkbench.Core.Maintenance;
using EasyDbc.Models;

namespace DbcWorkbench.App.Services;

public static class DbcFileLoader
{
    public static Dbc Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("DBC 文件路径不能为空", nameof(path));
        if (!File.Exists(path))
            throw new FileNotFoundException("DBC 文件不存在", path);

        return StrictDbcParser.ParsePath(path);
    }

    public static Dbc Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ArgumentException("DBC 文本不能为空", nameof(text));
        return StrictDbcParser.ParseText(text);
    }
}
