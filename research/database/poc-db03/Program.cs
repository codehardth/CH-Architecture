if (args is ["--check"] or ["--replay"] or ["--write"])
{
    Study.Run(args[0] == "--replay" ? Study.Replay() : await MongoLab.Run(), args[0] == "--write");
    return 0;
}
Console.Error.WriteLine("Use --replay, --check or --write");
return 2;
