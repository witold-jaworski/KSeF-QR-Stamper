# KSeF Stamper

Narzędzie linii poleceń, nanoszące na dokumenty PDF faktur kody QR wymagane przez Krajowy System e-Faktur (KSeF). Przystosowane do wsadowego przetwarzania serii dokumentów. Stworzone dla .NET Framework w wersji 4.7.2 lub wyższych. Wykorzystuje bibliotekę PDFsharp.

Spis treści:

<!-- TOC-->
  - [Argumenty linii poleceń](#argumenty-linii-poleceń)
  - [Plik konfiguracji programu](#plik-konfiguracji-programu)
    - [Sekcja MASK](#sekcja-mask)
  - [Format pliku wejściowego](#format-pliku-wejściowego)
  - [Kronikowanie "krok po kroku"](#kronikowanie-krok-po-kroku)
<!-- TOC -->

## Argumenty linii poleceń
<a name="argumenty-linii-polecen"></a>
* **<ścieżka do pliku z danymi wejściowymi>**.   
  To jedyny wymagany argument. Ścieżkę można także podawać względem położenia *Stamper.exe*. Opis formatu tego pliku - patrz [poniżej](#format-pliku-wejsciowego).
* **config**   
  Opcjonalny. Ścieżka do alternatywnego pliku \**.xml* z konfiguracją programu. Może być podana względem *Stamper.exe*. Szczegóły - por. sekcja ["Plik konfiguracji"](#plik-konfiguracji-programu).
* **source**   
  Opcjonalny. Alternatywna ścieżka do folderu ze źródłowymi plikami PDF. Może być podana względem *Stamper.exe*. Nadpisuje wartość podaną w pliku konfiguracji. Szczegóły - por. sekcja ["Plik konfiguracji"](#plik-konfiguracji-programu).
* **result**   
  Opcjonalny. Alternatywna ścieżka do folderu na wynikowe pliki PDF. Może być podana względem *Stamper.exe*. Nadpisuje wartość podaną w pliku konfiguracji. Szczegóły - por. sekcja ["Plik konfiguracji"](#plik-konfiguracji-programu).
* **ccopy**   
  Opcjonalny. Ścieżka do dodatkowego folderu na kopie wynikowych plików PDF. Takie "duplikaty" rezultatu są potrzebna niektórym użytkownikom programu do dalszego przetwarzania. Może być podana względem *Stamper.exe*. Nadpisuje wartość podaną w pliku konfiguracji. Szczegóły - por. sekcja ["Plik konfiguracji"](#plik-konfiguracji-programu).
* **options**   
  Opcjonalny. Flagi programu. Jeżeli podajesz więcej niż jedną - rozdziel je średnikiem. Aktualnie jest tylko jedna flaga - **verbose**. Włącza wyświetlanie w konsoli komunikatu o przetworzeniu każdej z faktur.
* **sid**   
  Opcjonalny. Unikalny identyfikator tej sesji ("sid" to skrót od "Session ID"). Stworzony specjalnie dla komponentu śledzącego "krok po kroku" wykonywanie zadania wsadowego (por. [poniżej](#kronikowanie-krok-po-kroku)).

Przykładowe wywołanie programu:

```
stamper.exe "..\..\invoice-list.txt" options verbose
```

Kody wyjścia programu (_exit code_):

* **0** - program zakończył działanie i "ostemplował" co najmniej jedną fakturę (lub plik wejściowy był pusty). Wynik dla każdej z faktur możesz sprawdzić za pomocą [kronikowania "krok po kroku"](#kronikowanie-krok-po-kroku).
* **1** - nie udało się "ostemplować" żadnej faktury z pliku wejściowego.
* **-1** - błąd krytyczny (np. brak pliku konfiguracji lub pliku wejściowego), albo wywołanie bez argumentów.

## Plik konfiguracji programu

Domyślnie plik konfiguracji programu nazywa się **Stamper.xml** i jest umieszczony w tym samym folderze, co *Stamper.exe*. Za pomocą argumentu linii poleceń **config** możesz wskazać inny plik.

Główny element struktury XML konfiguracji nazywa się **config**. Zawiera ustawienia ogólne, oraz dwie sekcje: **INVOICE** i **CERTIFICATE**, określające sposób umieszczenia odpowiednich kodów QR na fakturze. Może także zawierać opcjonalną sekcję [**MASK**](#sekcja-mask), zasłaniającą wybrany fragment strony. Na przykład:

```xml
<?xml version="1.0" encoding="utf-8"?>
<!-- Plik konfiguracyjny dla programu Stamper.exe  -->
<config>
	<!-- katalogi programu. NIGDY nie wstawiaj na końcu "\": -->
	<source>..\..\Testy\pdfs</source> <!-- katalog ze źródłowymi plikami PDF -->
	<result>..\..\Testy\results</result> <!-- katalog na pliki "ostemplowane" kodam QR -->
	<stepfiles>..\..\Testy\logs</stepfiles> <!-- opcjonalny: katalog do szczegółowej komunikacji z programem wywołującym -->
	
	<!-- opcjonalnie: enkodowanie pliku wejściowego (wpisz, jeżeli nie jest to utf-8) -->
	<encoding>windows-1250</encoding>

	<!-- opcjonalne: czy po naniesieniu kodu QR usuwać źródłowy plik PDF (o ile nie jest to jednocześnie plik wynikowy true/false -->
	<RemoveSourcePdf>false</RemoveSourcePdf> 

	<INVOICE>
	...
	</INVOICE>
	<CERTIFICATE>
	...
	</CERTIFICATE>
	<MASK> <!-- sekcja opcjonalna -->
	...
	</MASK>
</config>
```

Elementy obowiązkowe **config** to:

* **source** to folder ze źródłowymi plikami PDF ("do ostemplowania" kodami QR).
* **result** to folder na przetworzone ("ostemplowane") pliki PDF.
* sekcje **INVOICE** i **CERTIFICATE**.
>[!TIP]
>Zwróć uwagę, że w przedstawionym powyżej pliku konfiguracji nie ma katalogu **ccopy**. To parametr opcjonalny, gdy go nie podano, to program nie tworzy duplikatów wynikowych plików PDF.

Foldery **source** i **result** mogą być takie same. Wtedy "ostemplowany" plik zastępuje plik źródłowy.

Jeżeli opcjonalny element **RemoveSourcePdf** ma wartość _true_, program usuwa plik źródłowy po "ostemplowaniu" faktury i utworzeniu ewentualnej drugiej kopii (w **ccopy**). Nie robi tego, gdy **source** jest tym samym folderem, co **result** lub **ccopy**, ani gdy nie udało się utworzyć drugiej kopii.

>[!NOTE]
>W trakcie przetwarzania w folderze **result** pojawia się na chwilę plik tymczasowy *{Nazwa pliku faktury}.pdf.tmp*. Dopiero gdy jest kompletny, program zmienia jego nazwę na docelową. Dzięki temu w razie błędu nie zostaje tam uszkodzony PDF, a ewentualny poprzedni plik wynikowy pozostaje bez zmian. Użytkownik, który uruchamia program, musi mieć w tym folderze także prawo do zmiany nazw i usuwania plików.

Składnia sekcji **INVOICE** i **CERTIFICATE** jest identyczna. Opisują położenie i rozmiar kodu QR na pierwszej lub ostatniej stronie dokumentu PDF. Poniżej kodu QR znajduje się etykieta, o podanej w konfiguracji czcionce. Poniżej przykład definicji wymaganego przez KSeF kodu QR:

```xml
<!-- wszelkie współrzędne są w punktach, czyli 1/72 cala (to około 0.35mm). 
	Polożenie jest podawane dla lewego górnego narożnika obszaru (prostokąta obejmujacego tekst, obrazu kodu QR)
	Punkt 0,0 jest w lewym górnym narożniku strony.	Rozmiar pionowej strony A4 to 595x841 pt. 
	Wartości w pt podawaj  zawsze jako liczby całkowite (tak ustawiłem parser tego pliku)
	-->
	<INVOICE>
		<last-page>0</last-page> <!--	0, jeżeli na pierwszej stronie, 
										1 jeżeli na ostatniej, 
										-1 jeżeli ma dołączyć dodatkową, ostatnią stronę -->
		<QR>
			<!-- Kwadratowy kod QR -->
			<x>80</x>
			<y>65</y>
			<size>110</size>
			<!-- QR code jest kwadratem. Ten rozmiar obejmuje także 5% białe marginesy wokół kwadratu kodu -->
		</QR>
		<label>
			<!-- Numer KSEF / OFFLINE -->
			<font>Helvetica-Bold</font>
			<!-- Nazwa czcionki zainstalowanej w Windows, np. "Arial", "Verdana", "Times New Roman".
				 Styl podaj po myślniku: "Arial-Bold", "Arial-Italic", "Arial-BoldItalic".
				 Nadal działają nazwy standardowych fontów PDF: "Helvetica" (= Arial), "Courier" (= Courier New), "Times-Roman" (= Times New Roman)
				 i ich "mutacje": "Helvetica-Bold", "Courier-Bold", "Times-Bold".
				 Gdy na komputerze nie ma podanej czcionki, wynikiem jest *.fail -->
			<points>8</points> 	<!-- rozmiar czcionki -->
			<yoffset>15</yoffset>
			<!-- dodatkowe przesunięcie tekstu do dołu. Dostosuj do czcionki i ewentualnego zawinięcia tekstu -->
		</label>
	</INVOICE>
```

Czcionka etykiety (**font**) jest osadzana w wynikowym pliku PDF. Zamiast standardowych czcionek PDF program używa ich odpowiedników z Windows: "Helvetica" to Arial, "Courier" to Courier New, a "Times" to Times New Roman. Możesz także podać nazwę innej czcionki zainstalowanej w Windows, np. "Verdana" lub "Verdana-Bold". Nie można podać ścieżki do pliku czcionki.

Sekcja **CERTIFICATE** opisuje drugi kod QR, który ma być umieszczany tylko dla faktu wystawionych w trybie OFFLINE. Jej składnia jest identyczna jak **INVOICE**. Pamiętaj tylko, że kody QR certyfikatów powinny być większe, bo ich url są dużo dłuższe, 
>[!TIP]
>Jeżeli w sekcji **INVOICE** wymuszasz nową stronę (_last-page_=-1), to nie rób tego ponownie w sekcji **CERTIFICATE** (ustaw tam _last-page_=1).

### Sekcja MASK
<a name="sekcja-mask"></a>
Opcjonalna sekcja **MASK** opisuje biały prostokąt, zasłaniający fragment strony. Można go wykorzystać np. do ukrycia daty i godziny, które WebView2 umieszcza w nagłówku wydruku:

```xml
	<MASK>
		<width>100</width> <!-- szerokość prostokąta -->
		<height>30</height> <!-- wysokość prostokąta -->
		<x>0</x> <!-- opcjonalny. Domyślnie: 0 (lewa krawędź strony) -->
		<y>0</y> <!-- opcjonalny. Domyślnie: 0 (górna krawędź strony) -->
		<all-pages>1</all-pages> <!-- 0 (lub brak): tylko pierwsza strona, 1: wszystkie strony -->
	</MASK>
```

Współrzędne i rozmiary podawaj tak samo, jak dla kodów QR: w punktach, jako liczby całkowite, licząc od lewego górnego narożnika strony. Jeżeli nie ma tej sekcji, albo **width** lub **height** nie jest większe od zera, program niczego nie zasłania.

Maska jest rysowana przed kodami QR, więc nigdy ich nie zasłoni. Nie obejmuje także dodatkowej strony, dołączanej gdy _last-page_=-1.

>[!WARNING]
>Maska tylko zasłania tekst, ale nie usuwa go z pliku PDF. Nadal można go zaznaczyć i skopiować, więc nie używaj jej do ukrywania poufnych danych.

>[!TIP]
>Sekcja **MASK** jest włączona w przykładowym pliku *Stamper.xml*, dołączonym do programu. Usuń ją, jeżeli na Twoich fakturach w lewym górnym rogu strony jest coś, co powinno pozostać widoczne (np. logo).

## Format pliku wejściowego
<a name="format-pliku-wejsciowego"></a>
Plik tekstowy, w którym każda linia zawiera następujące elementy rozdzielone znakiem tabulacji (ASCII #9):

* **nazwa pliku pdf**   
  Nazwa z rozszerzeniem, ale bez ścieżki. (Program zakłada, że jest to **source** z pliku konfiguracji).
* **url linku do weryfikacji faktury**   
  (np. uzyskany z odp. wywołania biblioteki KSeF.Client MF)
* **numer KSEF**   
  lub, gdy jest jeszcze nieznany, stały tekst "OFFLINE".
* Opcjonalnie: **url do certyfikatu Wystawcy faktury**   
  Trzeba go podać, jeżeli poprzedni element to "OFFLINE". Dla faktur z numerem KSeF jest ignorowany. (Ten url można uzyskać np. z odp. wywołania biblioteki KSeF.Client MF).

Przykładowa zawartość:

```
FA\_3\_Przykład\_1.pdf	https://ksef-test.mf.gov.pl/client-app/invoice/9999999999/15-02-2026/X-wQflQVyRs1fImlI-xDPnWk1V37hys4O1lkx9iJbSA	9999999999-20230908-8BEF280C8D35-4D
FA\_3\_Przykład\_10.pdf	https://ksef-test.mf.gov.pl/client-app/invoice/9999999999/15-02-2026/s53ueEjp1GsSNo6JQsCrJqaAtZAol23eNPG8VHm5NQQ	9999999999-20230908-8BEF280C8D35-4D
FA\_3\_Przykład\_11.pdf	https://ksef-test.mf.gov.pl/client-app/invoice/9999999999/15-03-2026/Kcu1TWt83sGAdGnK9MW4zbQhUAriO3jTgc\_Uml456NE	OFFLINE	https://ksef-test.mf.gov.pl/client-app/certificate/Nip/1234567890/9999999999/2B10A313FDA65344/Kcu1TWt83sGAdGnK9MW4zbQhUAriO3jTgc\_Uml456NE/2r9v45n1QHbJKsJqJOFWLp\_TM67yOgMchIbw9Zc\_vY8FFz\_33obo-pSEJfCaMIXyPgIYjfQwH3WgGiWxX\_wd0A
```

Program pomija puste linie. Jeżeli w linii brakuje któregoś z wymaganych elementów, to odpowiednia faktura nie jest "ostemplowana", a program zgłasza błąd i przechodzi do następnej.

## Kronikowanie "krok po kroku"

Opcjonalnie program umożliwia raportowanie (logowanie) operacji "krok po kroku". Ta funkcja może być wykorzystywana przez program wywołujący np. do wyświetlania użytkownikowi postępu przetwarzania jakiejś długiej listy faktur.

Przed jej uruchomieniem należy przygotować folder na tymczasowe katalogi sesji programu. Wpisz jego ścieżkę w pliku konfiguracyjnym w opcjonalnym elemencie **stepfiles**:

```xml
<?xml version="1.0" encoding="utf-8"?>
<!-- Plik konfiguracyjny dla programu Stamper.exe  -->
<config>
	...
	<stepfiles>..\..\Testy\logs</stepfiles> <!-- opcjonalny: katalog do szczegółowej komunikacji z programem wywołującym -->
	...
```

Gdy ta informacja jest wpisana, możesz wywołać program z dodatkowym argumentem sid ("session ID"). To nazwa tymczasowego katalogu na pliki kroków, który program wywołujący utworzył w folderze **stepfiles**. Powinien to być jakiś unikalny tekst/liczba. Dobrym kandydatem jest np. aktualna liczba milisekund od 1 stycznia 2025, czy coś w tym rodzaju:

```
stamper.exe "..\..\invoice-list.txt" sid 838338
```

Tak wywołany Stamper po przetworzeniu każdej faktury wpisuje w folder *{stepfiles}\\838338\* mały plik tekstowy {Nazwa pliku faktury}.done*\* lub *{Nazwa pliku faktury}*<b>.fail</b>. W środku jest jedna lub kilka linii tekstu, opisujących wynik przetworzenia tego dokumentu.

Rozszerzenie \***.done** oznacza, że faktura została poprawnie "ostemplowana" (powstał plik wynikowy w folderze **result**). Jeżeli potem nie udało się utworzyć drugiej kopii (**ccopy**) lub usunąć pliku źródłowego (**RemoveSourcePdf**), to w środku są dodatkowe linie, zaczynające się od "UWAGA:". Na przykład:

```
Oznaczono kodem QR dla '9999999999-20260315-67CB79-348050-3E'
UWAGA: nie udało się umieścić drugiej kopii w '\\serwer\faktury': (opis błędu)
UWAGA: nie usunięto pliku źródłowego (krok pominięty)
```

Rozszerzenie \***.fail** sygnalizuje, że "ostemplowanie" się nie powiodło. W środku pliku jest opis błędu.

Program wywołujący może w trakcie działania Stamper usuwać z katalogu tymczasowego pliki *.done* i *.fail*, które już odczytał.

Gdy Stamper zakończy działanie, program wywołujący powinien usunąć cały katalog *sid* (w przykładzie powyżej to *\\838338*), aby nie pozostawiać po sobie "śmieci".

