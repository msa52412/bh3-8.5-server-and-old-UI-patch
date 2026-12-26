using KianaBH.Database;
using KianaBH.Enums.Player;
using KianaBH.Util.Extensions;

namespace KianaBH.GameServer.Command.Commands;

/// <summary>
/// 手动落盘。默认 60 秒自动存一次，这个指令用于「马上要关服 / 刚刷完东西」时立刻写库。
/// 用法：/save   或   /save @100001
/// </summary>
[CommandInfo("save", "Game.Command.Save.Desc", "Game.Command.Save.Usage", ["sv"], [PermEnum.Admin, PermEnum.Support])]
public class CommandSave : ICommands
{
    [CommandDefault]
    public async ValueTask Save(CommandArg arg)
    {
        if (arg.TargetUid != 0)
            DatabaseHelper.MarkDirty(arg.TargetUid);

        var pending = DatabaseHelper.DirtyCount;
        if (pending == 0)
        {
            await arg.SendMsg("没有待保存的改动（数据已在库里）");
            return;
        }

        DatabaseHelper.SaveDatabase();
        await arg.SendMsg($"已落盘，共 {pending} 个账号");
    }
}
