# 离线签名工具

从仓库根目录执行。需要 .NET 10 SDK，首次还原需提供 BouncyCastle.Cryptography 2.7.0 包。已有包缓存时可在还原命令中加 `-p:NuGetAudit=false` 跳过联网审计。

```sh
dotnet build windows/ReleaseTool -c Release
dotnet windows/ReleaseTool/bin/Release/net10.0/ReleaseTool.dll self-test
```

以下示例使用 POSIX Shell。请把私钥保存在仓库和输出目录之外。已有 Ed25519 PKCS#8 PEM 私钥可直接使用，**仅首次建立全新签名身份时**执行 `init-key`。新密钥不能给已使用旧公钥的客户端提供更新。

```sh
tool=windows/ReleaseTool/bin/Release/net10.0/ReleaseTool.dll
key="$HOME/.r3e-signing/release.pem"
# dotnet "$tool" --key "$key" init-key
dotnet "$tool" --key "$key" pack translations/zh-translations.csv build/pack
```

`init-key` 拒绝覆盖，Unix 文件权限为 0600，Windows 创建仅当前用户可访问的 ACL。私钥未加密。`pack` 读取 UTF-8 的两列 CSV，保留带引号的多行译文，跳过空译文。交给 Windows 构建机的是 `build/pack` 下的公钥与签名包。

在可信的 Windows 机器上用 `windows/build.ps1` 完成正式版程序与安装包验证，再把输出目录和配套回执带回签名机。示例中的标签和路径须换成实际值。

```sh
dotnet "$tool" --key "$key" manifest dist/v0.4.4 v0.4.4 --verification dist/v0.4.4.verification.json --pack-dir build/pack
```

工具检查正式版标志、版本、程序和安装包哈希、公钥、包签名、译文数量与兼容标记，仅写入 `SHA256SUMS.txt` 和 `SHA256SUMS.sig`。兼容期由构建脚本决定。回执本身未签名，须通过可信渠道取得。离线工具无法自行证明 Windows 验证曾运行。命令失败时请停止发布，已有旧清单可能仍在目录内。
