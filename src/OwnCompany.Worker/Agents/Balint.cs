using OwnCompany.Core;
using OwnCompany.Worker.Code;
using OwnCompany.Worker.Files;

namespace OwnCompany.Worker.Agents;

/// <summary>
/// The developer. Works on a copy of one of the owner's projects, and can run a single command there, the one the owner gave for it. The
/// program commits what he wrote, the owner decides in the office if it's taken over.
/// </summary>
public class Balint : Colleague
{
    private readonly CodeRoom _code;
    private readonly FileRoom _room;
    private readonly Dictionary<long, HashSet<string>> _unfinished = new Dictionary<long, HashSet<string>>();

    public Balint(DeskTools tools, FileRoom room) : base(StaffList.Of(Staff.Balint), tools)
    {
        _code = tools.Code;
        _room = room;
    }

    protected override int Minutes => Tools.Options.CodeTimeoutMinutes;

    /// <summary>
    /// On a second try, or if the task was changed under his hands, he goes on where he left off, unless we were restarted in between.
    /// </summary>
    protected override async Task<string> Do(WorkItem item, CancellationToken token)
    {
        if (item.Project == null || item.ParentId == null) return await base.Do(item, token);
        try
        {
            bool _goesOn = _unfinished.Remove(item.ParentId.Value, out HashSet<string>? _touched);
            CodeSpace _space = _code.Enter(item.ParentId.Value, item.Project, !_goesOn);
            if (_goesOn) _space.Touched.UnionWith(_touched!);
            _unfinished[item.ParentId.Value] = _space.Touched;
            string _request = $"{Describe(item)}\n\nProject: {item.Project}. ";
            if (_goesOn) _request += "You have started on it already, git_diff shows how far you got. The task may have changed since, keep only what fits it.";
            _request += _space.Project.Check == "" ? "\nThere's no command to try it with." : "\nrun_check runs this: " + _space.Project.Check;

            CheckResult? _last = null;
            AgentTool[] _mine = _tools(item, _space, r => _last = r, token).Concat(Reading(item)).ToArray();
            string _answer = await Tools.Runner.Run(Staff.Balint, item.Id, new List<Storage.ChatLine>(), _request, _mine, item.IsCareful, token, new RunExtras(MaxSteps: 50));
            bool _isNew = _space.Commit($"{item.Title}\n\nFeladat #{item.ParentId}");
            _unfinished.Remove(item.ParentId.Value);
            if (!_isNew) return _answer;
            return _answer + "\n\n" + (_last == null ? Texts.CodeNotTried : _last.IsOk ? Texts.CodeCheckOk : Texts.CodeCheckBad);
        }
        catch (CodeException ex)
        {
            throw new AgentFailedException(ex.Message);
        }
    }

    protected override void GiveUp(WorkItem item, string reason)
    {
        if (item.ParentId != null) _unfinished.Remove(item.ParentId.Value);
        base.GiveUp(item, reason);
    }

    private List<AgentTool> _tools(WorkItem item, CodeSpace space, Action<CheckResult?> checkedAs, CancellationToken token)
    {
        string _changed(string done)
        {
            _code.ForgetCheck(space.TaskId);
            checkedAs(null);
            return done;
        }
        ToolField _path = new ToolField("path", "Path from the project's folder, like src/Program.cs");
        List<AgentTool> _all = new List<AgentTool>
        {
            new AgentTool("file_list", "Lists the files of the project.",
                new ToolField[] { new ToolField("folder", "Only what's under this one", false) },
                input => space.List(input.Optional("folder"))),
            new AgentTool("file_read", "Shows a text file. Long ones come in parts.",
                new ToolField[] { _path, new ToolField("from", "First line to show, 1 if left out", false) },
                input =>
                {
                    string _file = input.Text("path");
                    if (!int.TryParse(input.Optional("from") ?? "1", out int _from)) throw new ArgumentException("from has to be a number");
                    return space.Read(_file, _from);
                }),
            new AgentTool("code_search", "Finds a text in all the files, with line numbers. Upper and lower case don't matter.",
                new ToolField[] { new ToolField("text", "Exactly this text, it isn't a pattern") },
                input => space.Search(input.Text("text"))),
            new AgentTool("file_edit", "Changes one place in a file.",
                new ToolField[]
                {
                    _path,
                    new ToolField("old_text", "What's there now, copied exactly. Has to be in the file once"),
                    new ToolField("new_text", "What comes in its place. Leave out to delete it", false)
                },
                input => { space.Edit(input.Text("path"), input.Text("old_text"), input.Optional("new_text") ?? ""); return _changed("Done."); }),
            new AgentTool("file_write", "Makes a new file, or writes a whole one over. To change a part of one use file_edit, that's cheaper.",
                new ToolField[] { _path, new ToolField("text", "Everything that should be in it") },
                input => { space.Write(input.Text("path"), input.Text("text")); return _changed("Done."); }),
            new AgentTool("file_delete", "Deletes a file.", new ToolField[] { _path }, input => { space.Delete(input.Text("path")); return _changed("Gone."); }),
            new AgentTool("git_diff", "Shows everything that changed in this task, earlier rounds included.", new ToolField[0], input => space.Diff()),
            new AgentTool("run_check",
                "Runs the project's own command, the build or the tests, and shows the end of what it wrote. There's no internet there, so no new packages.",
                new ToolField[0],
                input =>
                {
                    CheckResult _result = _code.Check(space, token);
                    checkedAs(_result);
                    return (_result.IsOk ? "It went through.\n" : "It failed.\n") + _result.Output;
                }),
        };
        List<string> _papers = Tools.Registry.PapersOf(item);
        if (_papers.Count == 0) return _all;
        _all.Add(new AgentTool("document_copy", "Puts a document that came with the task into the project as it is, a picture or a data file for example.",
            new ToolField[] { new ToolField("no", "Its registry number: " + string.Join(", ", _papers)), _path },
            input =>
            {
                string _no = input.Text("no").Trim();
                if (!_papers.Contains(_no)) throw new ArgumentException("only for these: " + string.Join(", ", _papers));
                FetchedCopy _copy = _room.Fetch(Tools.Registry.Read(_no)!.Entry).GetAwaiter().GetResult();
                if (_copy.Path == null) return "It didn't work: " + _copy.Problem;
                space.Take(_copy.Path, input.Text("path"));
                return _changed("Done.");
            }));
        return _all;
    }
}
