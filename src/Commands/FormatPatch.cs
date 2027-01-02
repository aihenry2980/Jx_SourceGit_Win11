namespace SourceGit.Commands
{
    public class FormatPatch : Command
    {
        public FormatPatch(string repo, string commit, string saveTo)
        {
            WorkingDirectory = repo;
            Context = repo;
            Editor = EditorType.None;
            var noEncode = Native.OS.GitVersion >= Models.GitVersions.ENCODE_EMAIL_HEADERS ?
                "-c format.encodeEmailHeaders=false " : string.Empty;
            Args = $"{noEncode}format-patch {commit} -1 --output={saveTo.Quoted()}";
        }
    }
}
