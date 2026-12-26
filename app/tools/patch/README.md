# 客户端补丁源码（bh3patch.dll / p220.dll）

本目录保存 8.5 客户端补丁的源码：

- `bh3patch.c`：综合静态补丁单 DLL（A~L 多组 hook，配置开关在同目录 `bh3patch.ini`）。
- `../patches/p220.c`：渲染背景补丁（p220.dll，修复角色页背景 RT）。

编译产物已放在 `app\client\`：
- `bh3patch.dll` + `bh3patch.ini`
- `p220.dll`
- 注入由 `version.dll` 读取 `libraries.txt`（内容：`p220.dll`、`bh3patch.dll`）完成。

## 编译命令

需要 zig（开发机路径 `C:\bin\zig-x86_64-windows-0.17.1\zig.exe`，或自行安装同版本 zig）：

```bash
# bh3patch.dll
zig cc -target x86_64-windows-gnu -shared -O2 -o bh3patch.dll bh3patch.c

# p220.dll（在 app\tools\patches 下）
zig cc -target x86_64-windows-gnu -shared -O2 -o p220.dll p220.c
```

编译后把 `bh3patch.dll` 复制到 `app\client\bh3patch.dll`（同时保留 `bh3patch.ini`）。
`bh3patch.ini` 中所有分组开关均支持热读/重启回滚，详见源码顶部注释。

## 注意

- 不同客户端版本/VN 的 RVA 会变化，源码中的 hook 站点都带序言字节校验，不匹配会只记日志跳过，不会写坏进程。
- 运行日志写入 `app\client\bh3patch.log`；p220 日志在 `app\client\p220.log`。
- 打包/发布细节见 `doc\发布流程_8.5server打包_20261222.md`。
