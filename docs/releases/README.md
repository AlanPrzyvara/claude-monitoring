# Como publicar uma release

As releases são geradas e publicadas pelo GitHub Actions ([`.github/workflows/release.yml`](../../.github/workflows/release.yml))
quando uma tag `vX.Y.Z` é enviada. Nada precisa ser compilado na sua máquina.

## Passo a passo

1. Escreva as notas da versão em `docs/releases/X.Y.Z.md` (Markdown; vira o texto da release no GitHub).
   Sem esse arquivo, o GitHub gera as notas automaticamente a partir dos commits.
2. Atualize `<Version>` em [`Directory.Build.props`](../../Directory.Build.props) para `X.Y.Z`.
3. Faça commit e crie a tag no mesmo commit:

   ```powershell
   git add Directory.Build.props docs/releases/X.Y.Z.md
   git commit -m "chore: release X.Y.Z"
   git tag -a vX.Y.Z -m vX.Y.Z
   git push origin main vX.Y.Z
   ```

4. Acompanhe em **Actions › Release**. O workflow:
   - confere se a tag é igual ao `<Version>` do `Directory.Build.props` (se não for, falha antes de compilar);
   - roda os testes (C# e Node);
   - baixa o pacote completo da última release (`vpk download github`) para gerar o delta;
   - roda `scripts/release.ps1` (`dotnet publish` + `vpk pack`);
   - cria a release `vX.Y.Z` com **todos** os arquivos (Setup.exe, Portable.zip, `.nupkg` completo e delta,
     `releases.win.json`, `assets.win.json`, `RELEASES`) e a marca como a mais recente.

   Em poucos minutos os apps instalados encontram a atualização sozinhos.

Também dá para disparar manualmente em **Actions › Release › Run workflow** informando a versão: o `<Version>` do
branch escolhido tem que ser igual, e a tag é criada no commit compilado (se já existir, tem que apontar para ele).

### Se algo der errado

- **Tag errada / versão diferente**: apague a tag (`git push origin :refs/tags/vX.Y.Z` e `git tag -d vX.Y.Z`),
  corrija e crie de novo.
- **Falhou depois de compilar**: os arquivos ficam como *artifact* da execução por 7 dias.
- **A release já existe**: o workflow não sobrescreve; apague a release no GitHub antes de rodar de novo.
- Gerar localmente continua funcionando: `./scripts/release.ps1 -Version X.Y.Z` (saída em `releases/X.Y.Z`). Para isso é preciso ter as ferramentas de compilação C++ do Visual Studio (MSVC), porque o executável do hook é compilado em código nativo (NativeAOT).

## Custo

O GitHub Actions é **gratuito para repositórios públicos**. Em repositório privado, usa os minutos gratuitos do mês
da conta (2.000 no plano Free), e os runners **Windows contam em dobro** (cada minuto vale 2). Uma release leva
algo em torno de 10 a 15 minutos de runner, e o CI de cada push/PR uns 5 minutos.
