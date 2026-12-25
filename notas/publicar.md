# Lancar uma versao do MacSnap

So com o ok do usuario. Comandos comuns, um por vez, sem .ps1 (o Kaspersky ja acusou um do LanDrop). `$o` e uma pasta vazia, com `/` nos caminhos.

1. Mudar `<Version>` em `MacSnap.csproj` e rodar `dotnet run --project testes`.
2. `dotnet publish MacSnap.csproj -c Release --no-self-contained -p:DebugType=none -p:OutDir=$o/bin/ -p:IntermediateOutputPath=$o/obj/ -o $o/app`
3. `dotnet build instalador/Instalador.csproj -c Release -p:Version=X.Y.Z -p:BaseIntermediateOutputPath=$o/obj1/ -p:OutDir=$o/desinstalar/`
4. `node notas/pacote.mjs $o X.Y.Z "Notas." $o/desinstalar/Desinstalar.exe <pasta do projeto>`: poe LICENSE, Desinstalar.exe e arquivos.txt no pacote, faz o zip e assina o versao.json.
5. Instalador: o comando do passo 3 com `-p:Pacote=$o/MacSnap.zip`, `obj2/` e `-p:OutDir=$o/instalar/`.
6. Provar: versao anterior com `--teste <pasta>` e `MACSNAP_ATUALIZAR_DE=http://127.0.0.1:porta/`, servindo `latest/download/versao.json` e `download/vX.Y.Z/MacSnap.zip`.
7. Release `vX.Y.Z` com `MacSnap-Instalador.exe`, `MacSnap.zip` e `versao.json`. Os nomes nao podem mudar.

Passos de teste do app (`--teste <pasta> --passos ...`): ver `Snapshots.cs`. `direto:` e `janela:` nao cobrem a tela do usuario; `modo:` cobre.
`atualizacoes.pem` nunca vai para o git nem e recriado.
