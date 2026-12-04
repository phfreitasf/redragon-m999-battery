# Bateria do Redragon King Ultra M999 na bandeja do Windows

Programinha que mostra a **% de bateria do mouse sem fio Redragon King Ultra M999** (pelo receptor USB 2.4 GHz) como um ícone perto do relógio do Windows.

![Prévia do ícone e do painel](docs/preview.png)

O Windows não mostra a bateria desse mouse porque o receptor não usa o padrão HID de bateria. O app oficial da Redragon mostra a bateria, mas só com a janela aberta. Este programa faz a mesma pergunta ao mouse em segundo plano e mostra o resultado na bandeja.

## Recursos

- Ícone com o número da bateria e uma barrinha de nível, desenhado pixel a pixel pra ficar nítido em 16×16
- Cores por nível: normal acima de 50%, amarelo de 21% a 50%, vermelho até 20%
- Acompanha o tema claro ou escuro da barra de tarefas
- Clique no ícone: painel no estilo do Windows 11 com a %, a barra de bateria e a hora da última leitura
- Notificação quando a bateria cai pra 20% e pra 10%
- Botão direito: atualizar agora, iniciar com o Windows, sair
- Lê a cada 60 s (cada leitura leva menos de 0,1 s). Mostra `--` se o mouse estiver desligado
- Encontra o receptor em qualquer porta USB e continua funcionando se você tirar e colocar de volta
- Não precisa do app da Redragon nem de administrador

## Compatibilidade

Testado com o **Redragon King Ultra M999** no modo 2.4 GHz, receptor `VID_320F` / `PID_226F` (aparece como "2.4G Wireless Receiver"), no Windows 11.

Outros mouses Redragon que usam o mesmo receptor e o mesmo app podem funcionar, mas não foram testados. Bluetooth e cabo não são suportados.

## Instalação

Requisitos: Windows 10 ou 11 com o .NET Framework 4.x, que já vem no Windows.

```powershell
git clone https://github.com/phfreitasf/redragon-m999-battery
cd redragon-m999-battery
powershell -ExecutionPolicy Bypass -File build.ps1
.\bin\MouseBattery.exe
```

Depois, no botão direito do ícone, marque **Iniciar com o Windows**.

> O Windows costuma esconder ícones novos na setinha `^` da bandeja. Arraste o ícone pra barra, ou ative em
> Configurações → Personalização → Barra de tarefas → Outros ícones da bandeja do sistema.

## Como funciona (protocolo)

O protocolo foi descoberto capturando com o [USBPcap](https://desowin.org/usbpcap/) o que o app oficial "Redragon M999" troca com o receptor.

- Interface: HID vendor-defined `MI_01 & COL02` (Usage Page `0xFF1C`, Usage `0x92`), relatórios de 64 bytes, report ID `0x04`
- Formato do comando: `04 <cmd+len> 00 <cmd> <len> 00 …` (o byte 1 é a soma de `cmd` e `len`)

| Passo | Envia | Recebe |
|---|---|---|
| Ping | `04 AA 00 AA 00 …` | `04 AA 00 AA 00 00 00 00 FF …` |
| Bateria | `04 1C 00 1A 02 00 …` | `04 1C 00 1A 02 00 00 00 `**`59`**` 00 …` |

O 9º byte da resposta (índice 8) é a bateria em %. No exemplo, `0x59` = 89%.

Se o `1A` não responder ou voltar zerado, o programa repete a sequência que o app oficial manda ao abrir e tenta de novo, então o app da Redragon não precisa ficar aberto. A sequência é só de leituras de configuração (`03`, `05`, `07`), abertura e fechamento de sessão (`01`/`02`), `19` e `AA`: nenhum comando leva dados, então nada é gravado no mouse.

Cada leitura é registrada em `log.txt`, ao lado do `.exe` (até ~200 KB).

## Logitech

Também lê teclados e mouses Logitech ligados num receptor Unifying, Nano ou Lightspeed. Cada aparelho ganha um ícone próprio na bandeja. Testado com o receptor Nano `VID_046D` / `PID_C534` e um teclado e um mouse que usam a feature HID++ `0x1000`.

- Protocolo: HID++ nas coleções vendor `0xFF00` (relatório curto `0x10` e longo `0x11`), slots 1–6 do receptor
- Bateria: feature `0x1004` (Unified Battery) ou `0x1000` (Battery Status), byte 4 da resposta = %
- Muitos aparelhos só informam degraus aproximados (ex.: 70, 30, 5), então o app mostra **Boa** (> 50), **Média** (21–50) ou **Baixa** (≤ 20) e um ícone de pilha, sem número
- Não suportado: receptor Bolt, aparelhos HID++ 1.0 antigos e os que só informam a tensão (`0x1001`)
- Os aparelhos são procurados quando o app abre. Se você parear um novo, reinicie o app
- Diagnóstico no console: `tools\Listar.cs` (o comando de compilação está no topo do arquivo)

## Desinstalar

Clique com o botão direito no ícone, desmarque "Iniciar com o Windows", clique em **Sair** e apague a pasta.

## Licença

MIT. Projeto não oficial, sem relação com a Redragon.
