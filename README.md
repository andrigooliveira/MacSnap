<p align="center"><img src="assets/logo.svg" width="112" alt="Logo do MacSnap"></p>

# MacSnap

Captura e gravação de tela para Windows, no jeito do Mac: escolha a área, e a captura aparece em uma miniatura no canto, pronta para arrastar, copiar, editar ou fixar. Sem conta, sem nuvem e com o código todo aqui.

Feito para uso pessoal, em C# e WPF, com o visual do [MacBar](https://github.com/andrigooliveira/MacBar).

![Editor do MacSnap com uma seta e um texto sobre a captura, a miniatura no canto e a barra de captura](assets/imagens/editor.jpg)

## O que faz

- **Captura** de uma área, com lupa e medidas; de uma janela, inteira mesmo com outra por cima, com cantos e sombra; da tela; ou da última área de novo.
- **Captura com rolagem:** rola a página sozinho e junta tudo em uma imagem só.
- **Gravação** em MP4, com o som do computador e o microfone, ou em GIF. Dá para pausar.
- **Texto:** copia o que está escrito em uma área, com o leitor do próprio Windows.
- **Editor:** setas, formas, lápis, marca-texto, texto, números, recorte, esconder partes e um fundo com margem.
- **Fixar na tela:** a captura fica por cima das outras janelas.
- **Miniatura** depois de cada captura, e as recentes na tela inicial, no ícone perto do relógio.

| Tela inicial, clara e escura | Fundo com margem no editor |
|---|---|
| ![Tela inicial do MacSnap nos temas claro e escuro](assets/imagens/inicio.jpg) | ![Editor do MacSnap com um fundo azul em volta da captura](assets/imagens/fundo.jpg) |

| Atalho | O que faz |
|---|---|
| `Alt+Shift+4` | Capturar uma área |
| `Alt+Shift+3` | Capturar a tela inteira |
| `Alt+Shift+5` | Barra com todas as opções |
| `Alt+Shift+6` | Gravar a tela |
| `Alt+Shift+2` | Copiar o texto de uma área |

Todos mudam em Ajustes → Atalhos, onde a tecla Print Screen também pode capturar a área, a tela ou abrir a barra. O `Win+Shift+S` também pode abrir a barra: ali mesmo, clique em **Escolher** e defina o MacSnap para MS-SCREENCLIP na tela do Windows. Na barra, a captura sai ao soltar a seleção. Ao escolher a área, segure Espaço para movê-la; Esc cancela.

## Instalar

Baixe o [MacSnap-Instalador.exe](https://github.com/andrigooliveira/MacSnap/releases/latest/download/MacSnap-Instalador.exe) e abra. Ele não tem assinatura digital, então o Windows pode avisar que o editor é desconhecido. Se faltar o .NET 11, ele o baixa da Microsoft. O MacSnap fica na sua conta e não pede administrador; só o .NET pede.

Fala português, inglês, espanhol, francês, chinês, japonês e russo. Para remover, use **Aplicativos instalados** no Windows. Os ajustes ficam em `%USERPROFILE%\.macsnap`, e a remoção pergunta se deve apagá-los.

O MacSnap procura uma versão nova no GitHub a cada seis horas e se atualiza quando não há captura nem janela aberta. Dá para desligar isso nos Ajustes.

## Segurança

- **Nada sai do computador.** A única ligação é a consulta ao GitHub por versão nova. Não há estatística de uso.
- **A atualização é assinada.** O MacSnap só instala um pacote assinado com uma chave que não fica no GitHub.
- **Não lê o teclado.** Os atalhos são registrados no Windows, que avisa o app só quando um deles é apertado.
- **As janelas do MacSnap não aparecem** nas capturas nem nas gravações.

O que convém saber:

- **Para esconder senhas e dados, use a Tarja.** Blocos e desfoque às vezes podem ser desfeitos; a tarja apaga de verdade.
- **As capturas não são criptografadas.** Ficam como imagens comuns na pasta escolhida, e as últimas também nos recentes.
- **O som do computador inclui tudo o que estiver tocando**, também notificações e chamadas.
- Alguns programas e vídeos protegidos proíbem a captura e saem pretos.

## Compilar

Com o [SDK do .NET 11](https://dotnet.microsoft.com/download), sem bibliotecas de terceiros:

```powershell
dotnet build MacSnap.csproj -c Release
```

Os testes conferem a assinatura, a montagem da rolagem e as traduções:

```powershell
dotnet run --project testes
```

Para experimentar sem mexer nos seus ajustes nem na área de transferência:

```powershell
bin\Release\MacSnap.exe --teste C:\alguma\pasta
```

Quem fizer a própria versão cria uma chave e põe a parte pública, que o comando mostra, em `Updater.cs`:

```powershell
dotnet run --project testes -- chave atualizacoes.pem
```

## Licença

[MIT](LICENSE). O Liquid Glass veio do [liquid-dom](https://github.com/AndrewPrifer/liquid-dom): veja [AVISOS.md](AVISOS.md).
