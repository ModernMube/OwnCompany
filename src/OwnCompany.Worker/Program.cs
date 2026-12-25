using OwnCompany.Worker;
using OwnCompany.Worker.Claude;

if (args.Length == 3 && args[0] == "tools") return await ToolBridge.Run(args[1], args[2]);

WorkerApp.Build(args).Run();
return 0;
