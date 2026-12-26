# MyTaskTray

## Git の定型反映

このプロジェクトでユーザーが「いつもの反映で」と依頼したら、次の手順をまとめて実行する。
すでに済んでいる手順は飛ばし、残りから続ける。

1. 依頼対象の差分を確認し、`dotnet test tests/MyTaskTray.Tests/MyTaskTray.Tests.csproj -c Release` を実行する。失敗があれば反映せずに報告する。
2. `feature/<英語のケバブケース>` ブランチにコミットする。ブランチ名とコミットメッセージの書式は `.github/copilot-instructions.md` に従う。`Co-Authored-By` などの共同作成者の行は、マージコミットも含めて付けない。依頼と関係のない変更や未追跡ファイルは含めず、作業ツリーに残す。
3. `git fetch origin` で `origin/master` の状態を確認し、ローカルの `master` に `git merge --no-ff` で取り込む。マージコミットの要約は `merge(<scope>): <内容>を統合` とし、本文に箇条書きで概要を書く。
4. `git push origin master` を実行し、リモートの `master` がローカルと同じコミットになったことを確認する。強制プッシュはしない。

配布版（`C:\Users\hirok\Desktop\記録\Tools\MyTaskTray`）の更新は、この手順に含めない。ユーザーが別途依頼したときだけ行う。
