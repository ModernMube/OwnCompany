using OwnCompany.Core;
using OwnCompany.Worker.Code;

namespace OwnCompany.Worker.Agents;

/// <summary>
/// The developer. Works on a copy of one of the owner's projects, and can run a single command there, the one the owner gave for it. The
/// program commits what he wrote, the owner decides in the office if it's taken over.
/// </summary>
public class Balint : Colleague
{
    private readonly CodeRoom _code;
    private readonly Dictionary<long, HashSet<string>> _unfinished = new Dictionary<long, HashSet<string>>();

    public Balint(DeskTools tools) : base(StaffList.Of(Staff.Balint), tools) { _code = tools.Code; }

    protected override int Minutes => Tools.Options.CodeTimeoutMinutes;

    protected override async Task<string> Do(WorkItem item, CancellationToken token)
    {
        if (item.Project == null || item.ParentId == null) return await base.Do(item, token);
        try
        {
            //On a second try he goes on where he left off, unless we were restarted in between
            bool _goesOn = _unfinished.Remove(item.Id, out HashSet<string>? _touched);
            CodeSpace _space = _code.Enter(item.ParentId.Value, item.Project, !_goesOn);
            if (_goesOn) _space.Touched.UnionWith(_touched!);
            _unfinished[item.Id] = _space.Touched;
            CheckResult? _last = null;
            string _request = $"{Describe(item)}\n\nProject: {item.Project}. {(_goesOn ? "You have started on it already, git_diff shows how far you got." : "")}\n"
                + (_space.Project.Check == "" ? "There's no command to try it with." : $"run_check runs this: {_space.Project.Check}");

            string _answer = await Tools.Runner.Run(Staff.Balint, item.Id, new List<Storage.ChatLine>(), _request, _tools(_space, r => _last = r, token), item.IsCareful, token, new RunExtras(MaxSteps: 50));
            bool _isNew = _space.Commit($"{item.Title}\n\nFeladat #{item.ParentId}");
            _unfinished.Remove(item.Id);
            string _check = _last == null ? Texts.CodeNotTried : _last.IsOk ? Texts.CodeCheckOk : Texts.CodeCheckBad;
            return _isNew ? $"{_answer}\n\n{_check}" : _answer;
        }
        catch (CodeException ex)
        {
            throw new AgentFailedException(ex.Message);
        }
    }

    private AgentTool[] _tools(CodeSpace space, Action<CheckResult?> checkedAs, CancellationToken token)
    {
        string _changed(string done)
        {
            _code.ForgetCheck(space.TaskId);
            checkedAs(null);
            return done;
        }
        ToolField _path = new ToolField("path", "Path from the project's folder, like src/Program.cs");
        return new AgentTool[]
        {
            new AgentTool("file_list", "Lists the files of the project.", new ToolField[] { new ToolField("folder", "Only what's under this one", false) }, input => space.List(input.Optional("folder"))),
            new AgentTool("file_read", "Shows a text file. Long ones come in parts.", new ToolField[] { _path, new ToolField("from", "First line to show, 1 if left out", false) },
                input => space.Read(input.Text("path"), int.TryParse(input.Optional("from") ?? "1", out int _from) ? _from : throw new ArgumentException("from has to be a number"))),
            new AgentTool("code_search", "Finds a text in all the files, with line numbers. Upper and lower case don't matter.", new ToolField[] { new ToolField("text", "Exactly this text, it isn't a pattern") }, input => space.Search(input.Text("text"))),
            new AgentTool("file_edit", "Changes one place in a file.",
                new ToolField[] { _path, new ToolField("old_text", "What's there now, copied exactly. Has to be in the file once"), new ToolField("new_text", "What comes in its place. Leave out to delete it", false) },
                input => { space.Edit(input.Text("path"), input.Text("old_text"), input.Optional("new_text") ?? ""); return _changed("Done."); }),
            new AgentTool("file_write", "Makes a new file, or writes a whole one over. To change a part of one use file_edit, that's cheaper.",
                new ToolField[] { _path, new ToolField("text", "Everything that should be in it") },
                input => { space.Write(input.Text("path"), input.Text("text")); return _changed("Done."); }),
            new AgentTool("file_delete", "Deletes a file.", new ToolField[] { _path }, input => { space.Delete(input.Text("path")); return _changed("Gone."); }),
            new AgentTool("git_diff", "Shows everything that changed in this task, earlier rounds included.", new ToolField[0], input => space.Diff()),
            new AgentTool("run_check", "Runs the project's own command, the build or the tests, and shows the end of what it wrote. There's no internet there, so no new packages.", new ToolField[0],
                input =>
                {
                    CheckResult _result = _code.Check(space, token);
                    checkedAs(_result);
                    return (_result.IsOk ? "It went through.\n" : "It failed.\n") + _result.Output;
                }),
        };
    }
}
