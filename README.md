# Hekate

Discord, Roblox ve Türkiye'de engellenen diğer siteleri açan küçük bir Windows uygulaması. Saatin yanında durur, istediğinde kapatırsın.

![Hekate arayüzü](taslak/arayuz.png)

## İndir

[Son sürümü indir](https://github.com/ynsemreylmz/Hekate/releases/latest/download/Hekate-by-Ladon.zip), ZIP'i kalıcı bir klasöre ayıkla ve `Hekate by Ladon.exe`'yi aç. Windows 10 veya 11 (64 bit) gerekir. Kurulum ve yönetici izni istemez.

Program Windows'un tanıdığı ücretli bir sertifikayla imzalı olmadığı için ilk açılışta SmartScreen uyarısı çıkabilir.

## Nasıl çalışır?

- Bilgisayarında yerel bir vekil sunucu (`127.0.0.1`) açar ve yalnızca seçtiğin siteleri ondan geçirir.
- DNS sorgularını şifreli yapar (DoH: Cloudflare, Quad9, Google).
- Bağlantının ilk paketini farklı biçimlerde böler ve internet sağlayıcında çalışan yöntemi kendisi bulur.
- Sürücü ya da Windows hizmeti kurmaz. Kapanınca Windows ve Discord ayarlarını eski haline getirir.
- HTTPS şifresini çözmez, sertifika kurmaz.

## Görünüm

Karanlık ve açık tema, on renk: mor, lacivert, mavi, turkuaz, yeşil, altın, turuncu, kırmızı, pembe, siyah.

![Renkler](taslak/renkler.png)

## Ping ve paket kaybı göstergesi

Ayarlardan ayrı ayrı açılır, başta ikisi de kapalıdır. Görev çubuğunda internet bağlantının pingini ve son bir dakikadaki paket kaybını gösterir. Bunun için saniyede bir Cloudflare, Google ya da Quad9 sunucularından en yakın olanına ping atar. Oyunların kendi sunucularına olan pingi farklı olabilir.

## İnternet sağlayıcısı

Ana ekranda sağlayıcının adı, sağlayıcının ağına (modemden sonraki ilk durağa) ve internete olan gecikme görünür. Yalnızca panel ya da gösterge açıkken ölçülür. Ad, internet adresinin son bölümü çıkarılarak şifreli DNS üzerinden Team Cymru kayıtlarından bulunur; hiçbir yere kaydedilmez.

## Sınırları

VPN değildir, IP adresini gizlemez. Her internet sağlayıcısında çalışacağı garanti değildir.

## Güncelleme

Açılıştan kısa süre sonra ve günde bir kez bu depodaki son sürüme bakar. Yeni sürümü sen onaylayınca indirir. Her sürüm ayrı bir anahtarla imzalanır; imzası tutmayan dosya kurulmaz.

## Derleme

.NET 10 SDK gerekir:

```
dotnet publish src/Hekate.csproj -c Release -o cikti
dotnet run --project tests
```
