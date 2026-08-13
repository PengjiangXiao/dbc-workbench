using static DbcWorkbench.Core.Test.DbcTestData;

namespace DbcWorkbench.Core.Test
{
    public class DiffFormatTests
    {
        [Test]
        public void SanitizeComment_KeepsNormalText()
        {
            Assert.That(DiffFormat.SanitizeComment("BMS故障等级"), Is.EqualTo("BMS故障等级"));
            Assert.That(DiffFormat.SanitizeComment(""), Is.EqualTo(""));
            Assert.That(DiffFormat.SanitizeComment(null), Is.EqualTo(""));
        }

        [Test]
        public void SanitizeComment_FlagsCorrupted()
        {
            // 含 U+FFFD 替换字符 → 显示为明确标记，而不是一串 �
            var corrupted = "BMS���";
            Assert.That(DiffFormat.IsCommentCorrupted(corrupted), Is.True);
            Assert.That(DiffFormat.SanitizeComment(corrupted), Is.EqualTo(DiffFormat.CorruptedCommentMark));
            Assert.That(DiffFormat.SanitizeComment(corrupted), Does.Not.Contain("�"));
        }

        [Test]
        public void CountCorruptedComments_CountsAcrossDbc()
        {
            var m1 = Msg(1, "M1", dlc: 8, signals: new[] { Sig("S1"), Sig("S2") });
            m1.Comment = "正常报文注释";
            m1.Signals[0].Comment = "坏�注释";   // 1 坏
            m1.Signals[1].Comment = "好注释";
            var m2 = Msg(2, "M2", dlc: 8);
            m2.Comment = "又一个坏�";              // 1 坏

            var dbc = MakeDbc(new[] { Node("A") }, new[] { m1, m2 });
            Assert.That(DiffFormat.CountCorruptedComments(dbc), Is.EqualTo(2));
        }
    }
}
