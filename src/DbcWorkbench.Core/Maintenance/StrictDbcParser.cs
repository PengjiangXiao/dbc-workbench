using EasyDbc.Models;
using EasyDbc.Observers;
using EasyDbc.Parsers;
using System.Text.RegularExpressions;

namespace DbcWorkbench.Core.Maintenance;

public static class StrictDbcParser
{
    private static readonly object Gate = new();

    public static Dbc ParsePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Parse(() => Parser.ParseFromPath(path), path);
    }

    public static Dbc ParseText(string text, string sourceName = "DBC text")
    {
        ArgumentNullException.ThrowIfNull(text);
        return Parse(() => Parser.Parse(text), sourceName);
    }

    private static Dbc Parse(Func<Dbc> parse, string sourceName)
    {
        lock (Gate)
        {
            var observer = new SimpleFailureObserver();
            Parser.SetParsingFailuresObserver(observer);
            try
            {
                Dbc dbc = parse() ?? throw new FormatException(
                    $"DBC 解析失败（{sourceName}）：解析器未返回结果。");
                IList<string> errors = observer.GetErrorList();
                if (errors.Count > 0)
                {
                    throw new FormatException(
                        $"DBC 解析失败（{sourceName}）：{string.Join("；", errors.Select(LocalizeParserError))}");
                }
                return dbc;
            }
            finally
            {
                Parser.SetParsingFailuresObserver(new SilentFailureObserver());
            }
        }
    }

    internal static string LocalizeParserError(string error)
    {
        Match lineMatch = Regex.Match(error, @"^(?<detail>.*) at line (?<line>\d+)$");
        string detail = lineMatch.Success ? lineMatch.Groups["detail"].Value : error;
        string lineSuffix = lineMatch.Success ? $"（第 {lineMatch.Groups["line"].Value} 行）" : string.Empty;

        string localized = detail switch
        {
            "[CM_] Comment syntax error" => "[CM_] 注释语法错误",
            "[ENVVAR_DATA_] Environment data variable syntax error" => "[ENVVAR_DATA_] 环境变量数据语法错误",
            "[BO_] Message syntax error" => "[BO_] 报文语法错误",
            "[EV_] Environment variable syntax error" => "[EV_] 环境变量语法错误",
            "[BU_] Node syntax error" => "[BU_] 节点语法错误",
            "[BA_DEF_] Property definition syntax error" => "[BA_DEF_] 属性定义语法错误",
            "[BA_] Property syntax error" => "[BA_] 属性语法错误",
            "[BA_DEF_DEF_] Property default value syntax error" => "[BA_DEF_DEF_] 属性默认值语法错误",
            "[SG_] Signal syntax error" => "[SG_] 信号语法错误",
            "[SIG_VALTYPE_] Signal value type syntax error" => "[SIG_VALTYPE_] 信号值类型语法错误",
            "[VAL_TABLE_] Value table definition syntax error" => "[VAL_TABLE_] 值表定义语法错误",
            "[VAL_] Value table syntax error" => "[VAL_] 值表语法错误",
            "[BO_TX_BU_] Extra message transmitters syntax error" => "[BO_TX_BU_] 附加发送节点语法错误",
            "Unknown syntax" => "无法识别的 DBC 语法",
            "No message has been defined yet" => "当前尚未定义报文",
            _ => LocalizeDynamicParserError(detail),
        };

        return localized + lineSuffix;
    }

    private static string LocalizeDynamicParserError(string detail)
    {
        Match match = Regex.Match(detail, @"^Duplicated message \(ID (?<id>\d+)\)$");
        if (match.Success)
        {
            return $"报文 ID {match.Groups["id"].Value} 重复";
        }

        match = Regex.Match(detail, @"^Duplicated node '(?<name>.*)'$");
        if (match.Success)
        {
            return $"节点 '{match.Groups["name"].Value}' 重复";
        }

        match = Regex.Match(detail, @"^Duplicated signal '(?<name>.*)' in message \(ID (?<id>\d+)\)$");
        if (match.Success)
        {
            return $"报文 ID {match.Groups["id"].Value} 中的信号 '{match.Groups["name"].Value}' 重复";
        }

        match = Regex.Match(detail, @"^Duplicated value table '(?<name>.*)'$");
        if (match.Success)
        {
            return $"值表 '{match.Groups["name"].Value}' 重复";
        }

        match = Regex.Match(detail, @"^Duplicated environment variable '(?<name>.*)'$");
        if (match.Success)
        {
            return $"环境变量 '{match.Groups["name"].Value}' 重复";
        }

        match = Regex.Match(detail, @"^Duplicated custom property '(?<property>.*)'$");
        if (match.Success)
        {
            return $"自定义属性 '{match.Groups["property"].Value}' 重复";
        }

        match = Regex.Match(detail, @"^Duplicated custom property '(?<property>.*)' in node '(?<name>.*)'$");
        if (match.Success)
        {
            return $"节点 '{match.Groups["name"].Value}' 中的自定义属性 '{match.Groups["property"].Value}' 重复";
        }

        match = Regex.Match(detail, @"^Duplicated custom property '(?<property>.*)' in environment variable '(?<name>.*)'$");
        if (match.Success)
        {
            return $"环境变量 '{match.Groups["name"].Value}' 中的自定义属性 '{match.Groups["property"].Value}' 重复";
        }

        match = Regex.Match(detail, @"^Duplicated custom property '(?<property>.*)' among global properties$");
        if (match.Success)
        {
            return $"全局自定义属性 '{match.Groups["property"].Value}' 重复";
        }

        match = Regex.Match(detail, @"^Duplicated custom property '(?<property>.*)' in message \(ID (?<id>\d+)\)$");
        if (match.Success)
        {
            return $"报文 ID {match.Groups["id"].Value} 中的自定义属性 '{match.Groups["property"].Value}' 重复";
        }

        match = Regex.Match(detail, @"^Duplicated custom property '(?<property>.*)' in signal '(?<name>.*)'$");
        if (match.Success)
        {
            return $"信号 '{match.Groups["name"].Value}' 中的自定义属性 '{match.Groups["property"].Value}' 重复";
        }

        match = Regex.Match(detail, @"^Duplicated environment variable '(?<variable>.*)' in node '(?<node>.*)'$");
        if (match.Success)
        {
            return $"节点 '{match.Groups["node"].Value}' 中的环境变量 '{match.Groups["variable"].Value}' 重复";
        }

        match = Regex.Match(detail, @"^Signal '(?<name>.*)' in message \(ID (?<id>\d+)\) not found$");
        if (match.Success)
        {
            return $"未找到报文 ID {match.Groups["id"].Value} 中的信号 '{match.Groups["name"].Value}'";
        }

        match = Regex.Match(detail, @"^Node '(?<name>.*)' not found$");
        if (match.Success)
        {
            return $"未找到节点 '{match.Groups["name"].Value}'";
        }

        match = Regex.Match(detail, @"^Message \(ID (?<id>\d+)\) not found$");
        if (match.Success)
        {
            return $"未找到报文 ID {match.Groups["id"].Value}";
        }

        match = Regex.Match(detail, @"^Environment variable '(?<name>.*)' not found$");
        if (match.Success)
        {
            return $"未找到环境变量 '{match.Groups["name"].Value}'";
        }

        match = Regex.Match(detail, @"^Custom property '(?<name>.*)' not found$");
        if (match.Success)
        {
            return $"未找到自定义属性 '{match.Groups["name"].Value}'";
        }

        match = Regex.Match(detail, @"^Table map '(?<name>.*)' not found$");
        if (match.Success)
        {
            return $"未找到值表映射 '{match.Groups["name"].Value}'";
        }

        match = Regex.Match(detail, @"^Out of bound value \[(?<value>.*)\] for '(?<name>.*)' property$");
        if (match.Success)
        {
            return $"属性 '{match.Groups["name"].Value}' 的值 [{match.Groups["value"].Value}] 超出范围";
        }

        match = Regex.Match(detail, @"^Out of index value \[(?<value>.*)\] for '(?<name>.*)' property$");
        if (match.Success)
        {
            return $"属性 '{match.Groups["name"].Value}' 的枚举索引 [{match.Groups["value"].Value}] 无效";
        }

        match = Regex.Match(detail, @"^Duplicate additional transmitter '(?<name>.*)' in message '(?<id>\d+)'$");
        if (match.Success)
        {
            return $"报文 ID {match.Groups["id"].Value} 中的附加发送节点 '{match.Groups["name"].Value}' 重复";
        }

        return "DBC 语法或引用错误";
    }
}
