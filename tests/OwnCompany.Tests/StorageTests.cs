using Microsoft.Data.Sqlite;
using OwnCompany.Core;
using OwnCompany.Relay;
using OwnCompany.Worker.Storage;

namespace OwnCompany.Tests;

/// <summary>Rules the databases have to keep on their own.</summary>
public class StorageTests
{
    [Fact]
    public async Task Same_source_gives_one_task()
    {
        await using (Office _office = new Office())
        {
            WorkItem _first = _office.Work.Add(new NewWork("a", "", "gmail", "x1"));
            WorkItem _second = _office.Work.Add(new NewWork("b", "", "gmail", "x1"));
            Assert.Equal(_first, _second);
        }
    }

    [Fact]
    public async Task Audit_cannot_be_rewritten()
    {
        await using (Office _office = new Office())
        {
            new AuditLog(_office.Db).Write("szintia", "test", null, "");
            Assert.Throws<SqliteException>(() => _office.Db.Exec("DELETE FROM Audit"));
            Assert.Throws<SqliteException>(() => _office.Db.Exec("UPDATE Audit SET Actor='x'"));
        }
    }

    [Fact]
    public async Task Interrupted_task_is_picked_up_again()
    {
        await using (Office _office = new Office())
        {
            _office.Work.Add(new NewWork("a", "", "telegram", "1") { Assignee = Staff.Szintia });
            Assert.NotNull(_office.Work.TakeNext(Staff.Szintia));
            Assert.Null(_office.Work.TakeNext(Staff.Szintia));
            Assert.Equal(1, _office.Work.RecoverInterrupted(Staff.Szintia));
            Assert.NotNull(_office.Work.TakeNext(Staff.Szintia));
        }
    }

    [Theory]
    [InlineData(10, 1)]
    [InlineData(4096, 1)]
    [InlineData(4097, 2)]
    [InlineData(9000, 3)]
    public void Long_text_is_cut_for_Telegram(int length, int parts)
    {
        string _text = new string('x', length);
        List<string> _parts = RelayStore.Split(_text);
        Assert.Equal(parts, _parts.Count);
        Assert.Equal(_text, string.Concat(_parts));
    }

    [Fact]
    public void Emoji_is_not_cut_in_half()
    {
        List<string> _parts = RelayStore.Split(new string('x', 4095) + "😀");
        Assert.Equal("😀", _parts[1]);
    }
}
