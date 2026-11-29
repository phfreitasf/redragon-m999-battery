# Bateria do Redragon King Ultra M999 na bandeja do Windows

Programinha que mostra a **% de bateria do mouse sem fio Redragon King Ultra M999** (pelo receptor USB 2.4 GHz) como um Ã­cone perto do relÃ³gio do Windows.

![PrÃ©via do Ã­cone e do painel](docs/preview.png)

O Windows nÃ£o mostra a bateria desse mouse porque o receptor nÃ£o usa o padrÃ£o HID de bateria. O app oficial da Redragon mostra a bateria, mas sÃ³ com a janela aberta. Este programa faz a mesma pergunta ao mouse em segundo plano e mostra o resultado na bandeja.

## Recursos

- Ãcone com o nÃºmero da bateria e uma barrinha de nÃ­vel, desenhado pixel a pixel pra ficar nÃ­tido em 16Ã—16
- Cores por nÃ­vel: normal acima de 50%, amarelo de 21% a 50%, vermelho atÃ© 20%
- Acompanha o tema claro ou escuro da barra de tarefas
- Clique no Ã­cone: painel no estilo do Windows 11 com a %, a barra de bateria e a hora da Ãºltima leitura
- NotificaÃ§Ã£o quando a bateria cai pra 20% e pra 10%
- BotÃ£o direito: atualizar agora, iniciar com o Windows, sair
- LÃª a cada 60 s (cada leitura leva menos de 0,1 s). Mostra `--` se o mouse estiver desligado
- Encontra o receptor em qualquer porta USB e continua funcionando se vocÃª tirar e colocar de volta
- NÃ£o precisa do app da Redragon nem de administrador

## Compatibilidade

Testado com o **Redragon King Ultra M999** no modo 2.4 GHz, receptor `VID_320F` / `PID_226F` (aparece como "2.4G Wireless Receiver"), no Windows 11.

Outros mouses Redragon que usam o mesmo receptor e o mesmo app podem funcionar, mas nÃ£o foram testados. Bluetooth e cabo nÃ£o sÃ£o suportados.

## InstalaÃ§Ã£o

Requisitos: Windows 10 ou 11 com o .NET Framework 4.x, que jÃ¡ vem no Windows.

```powershell
git clone https://github.com/phfreitasf/redragon-m999-battery
cd redragon-m999-battery
powershell -ExecutionPolicy Bypass -File build.ps1
.\bin\MouseBattery.exe
```

Depois, no botÃ£o direito do Ã­cone, marque **Iniciar com o Windows**.

> O Windows costuma esconder Ã­cones novos na setinha `^` da bandeja. Arraste o Ã­cone pra barra, ou ative em
> ConfiguraÃ§Ãµes â†’ PersonalizaÃ§Ã£o â†’ Barra de tarefas â†’ Outros Ã­cones da bandeja do sistema.

## Como funciona (protocolo)

O protocolo foi descoberto capturando com o [USBPcap](https://desowin.org/usbpcap/) o que o app oficial "Redragon M999" troca com o receptor.

- Interface: HID vendor-defined `MI_01 & COL02` (Usage Page `0xFF1C`, Usage `0x92`), relatÃ³rios de 64 bytes, report ID `0x04`
- Formato do comando: `04 <cmd+len> 00 <cmd> <len> 00 â€¦` (o byte 1 Ã© a soma de `cmd` e `len`)

| Passo | Envia | Recebe |
|---|---|---|
| Ping | `04 AA 00 AA 00 â€¦` | `04 AA 00 AA 00 00 00 00 FF â€¦` |
| Bateria | `04 1C 00 1A 02 00 â€¦` | `04 1C 00 1A 02 00 00 00 `**`59`**` 00 â€¦` |

O 9Âº byte da resposta (Ã­ndice 8) Ã© a bateria em %. No exemplo, `0x59` = 89%.

## Desinstalar

Clique com o botÃ£o direito no Ã­cone, desmarque "Iniciar com o Windows", clique em **Sair** e apague a pasta.

## LicenÃ§a

MIT. Projeto nÃ£o oficial, sem relaÃ§Ã£o com a Redragon.
