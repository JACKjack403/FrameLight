# 发布流程 · Release workflows

[v0.2.0 发布任务](release-v0.2.0.yml)从触发任务的主分支提交中读取 Windows x64 压缩包，检查 SHA-256 和 ZIP 完整性。首次发布后，任务会下载并复核附件。重复运行会保留已有版本。

The [v0.2.0 workflow](release-v0.2.0.yml) reads the Windows x64 ZIP at the triggering main branch commit, checks the SHA-256 digest and archive integrity, then downloads the published ZIP to verify its digest. Reruns keep the existing release.

[历史版本 v0.1.0 · Previous release](https://github.com/JACKjack403/FrameLight/releases/tag/v0.1.0) · [v0.1.0 workflow](release-v0.1.0.yml)
