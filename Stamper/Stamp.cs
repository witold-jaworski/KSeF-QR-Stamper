using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using iText.IO.Font.Constants;
using iText.IO.Font.Otf;
using iText.IO.Image;
using iText.Kernel.Font;
using iText.Kernel.Geom;
using iText.Kernel.Pdf;
using iText.Kernel.Pdf.Action;
using iText.Kernel.Pdf.Canvas;
using iText.Layout;
using iText.Layout.Element;
using iText.Layout.Properties;
using QRCoder;

namespace Stamper
{


	//Metody związane bezpośrednio z modyfikacją pliku PDF i tworzeniem kodu QR
	internal partial class Program
	{

		//Przetwarza PDF
		//Argumenty:
		//	srcPath:	ścieżka do pliku PDF, który ma być "ostemplowany"
		//	dstPath:	ścieżka do wynikowego pliku PDF (jest w tej procedurze tworzony). Może być taka sama, jak srcPath
		//	item:		elementy linii pliku poleceń, sprawdzone przez CheckItem()
		//Wynik powstaje w pliku tymczasowym (*.tmp, w folderze wynikowym), który dopiero po pomyślnym zakończeniu zastępuje dstPath.
		//Dzięki temu w razie błędu nie zostaje tam uszkodzony PDF, a ewentualny poprzedni plik pozostaje nienaruszony.
		private static void Stamp(string srcPath, string dstPath, string[] item)
		{
			string tmpPath = dstPath + ".tmp";
			try
			{
				//pdf i doc celowo nie są w using: po błędzie ich zamykanie mogłoby zgłosić kolejny wyjątek, zasłaniający ten właściwy.
				//Do zwolnienia plików wystarczy zamknięcie reader i writer.
				using (PdfReader reader = new PdfReader(srcPath))
				using (PdfWriter writer = new PdfWriter(tmpPath))
				{
					PdfDocument pdf = new PdfDocument(reader, writer);
					Document doc = new Document(pdf);

					MaskDate(pdf); //Ewentualne zasłonięcie daty/godziny w nagłówku. Przed kodami QR, aby ich nie zasłonić

					PlaceQR("INVOICE", pdf, doc, item[1], item[2]); //Kod QR I - zawsze
					if (IsOffline(item))
						PlaceQR("CERTIFICATE", pdf, doc, item[3], "CERTYFIKAT"); //Kod QR II - gdy OFFLINE.

					doc.Close(); //Zamyka także pdf
				}
				//File.Move() w .NET Framework nie potrafi zastąpić istniejącego pliku
				if (!MoveFileEx(tmpPath, dstPath, MOVEFILE_REPLACE_EXISTING))
					throw new System.IO.IOException($"Nie można zapisać pliku '{dstPath}': {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
			}
			catch
			{
				try { System.IO.File.Delete(tmpPath); } catch { } //Posprzątaj, ale zgłoś pierwotny błąd
				throw;
			}
		}

		private const int MOVEFILE_REPLACE_EXISTING = 1;

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool MoveFileEx(string existingFileName, string newFileName, int flags);

		//Przetwarza PDF
		//Argumenty:
		//	srcPath:	ścieżka do pliku PDF, który ma być "ostemplowany"
		//	dstPath:	ścieżka do wynikowego pliku PDF (jest w tej procedurze tworzony)
		//	QRtext:		wyrażenie, które ma być zakodowane w kodzie QR
		//	nrKSeF:		numer KSeF (może być "", gdy nieznany)
		//	lastPage:	opcjonalny. True, gdy umieszczać na ostatniej stronie 
		private static void PlaceQR(string QrType, PdfDocument pdf, Document doc, string QRtext, string label)
		{
			int x;
			int y;
			int page = 1;
			Int32.TryParse(Cnf($"{QrType}/last-page"), out int lastPage);

			ImageData code = CreateQRCode(QRtext);

			float QRsize = Int32.Parse(Cnf($"{QrType}/QR/size"));
			x = Int32.Parse(Cnf($"{QrType}/QR/x"));
			y = Int32.Parse(Cnf($"{QrType}/QR/y"));
			

			if (lastPage < 0) //Dodaj nową stronę
			{
				doc.Add(new AreaBreak(AreaBreakType.LAST_PAGE)); //Pojęcia nie mam, dlaczego musi wystąpić ta linia.
				doc.Add(new AreaBreak(AreaBreakType.NEXT_PAGE));
				doc.Add(new Paragraph("Krajowy System e-Faktur:")); //i musi być dodany niepusty paragraf, bo nie będzie strony!
			}

			if (lastPage != 0) page = pdf.GetNumberOfPages();
			var box = pdf.GetPage(page).GetPageSize();

			if (label != "")
			{
				int points = Int32.Parse(Cnf($"{QrType}/label/points"));
				int yoffset = Int32.Parse(Cnf($"{QrType}/label/yoffset"));
				string font = Cnf($"{QrType}/label/font");

				Paragraph par = new Paragraph();
				par.SetFont(PdfFontFactory.CreateFont(font));
				par.SetFontSize(points);
				par.SetFontColor(iText.Kernel.Colors.ColorConstants.BLACK);
				par.SetFixedPosition(page, x, box.GetHeight() - (y + QRsize + points + yoffset), QRsize);
				par.SetTextAlignment(TextAlignment.CENTER);
				par.Add(label);
				par.SetProperty(Property.ACTION, PdfAction.CreateURI(QRtext));
				doc.Add(par);
			}

			PdfCanvas overlay = new PdfCanvas(pdf, page);

			overlay.AddImageFittedIntoRectangle(code, new iText.Kernel.Geom.Rectangle(x, box.GetHeight() - y - QRsize, QRsize, QRsize), false);
		}

		//Zwraca tekst przetworzony na kod QR w postaci obrazu iText
		//Argumenty:
		//	text:	tekst, który ma być zakodowany w kodzie QR
		//Procedura pomocnicza, dodana dla większej czytelności kodu
		private static ImageData CreateQRCode(string text)
		{

			QRCodeGenerator codeGenerator = new QRCodeGenerator();
			QRCodeData codeData = codeGenerator.CreateQrCode(text, QRCodeGenerator.ECCLevel.Q);
			QRCode code = new QRCode(codeData);
			System.Drawing.Image img = code.GetGraphic(PixelsPerQRdot);
			return ImageDataFactory.Create(img, null);
		}

		//Zasłania datę/godzinę w nagłówku białym prostokątem.
		//WebView2 (PrintToPdfAsync) umieszcza datę w lewym górnym rogu nagłówka; klienci nie chcą jej widzieć.
		//Domyślnie maskowana jest tylko PIERWSZA strona; klucz MASK/all-pages != 0 maskuje WSZYSTKIE strony.
		//UWAGA: prostokąt jedynie ZASŁANIA tekst — NIE usuwa go z pliku.
		//       Data pozostaje w strumieniu treści (da się ją zaznaczyć / skopiować / wyekstrahować).
		//       To zabieg czysto kosmetyczny; wystarczający, gdy chodzi tylko o to, by daty nie było widać.
		//Geometria pobierana z konfiguracji (sekcja MASK); współrzędne liczone od LEWEJ i GÓRNEJ
		//krawędzi strony — zgodnie z konwencją stosowaną w PlaceQR.
		//Maska jest OPCJONALNA: dopóki w konfiguracji nie ma niezerowej szerokości i wysokości,
		//ta procedura nic nie zrobi
		private static void MaskDate(PdfDocument pdf)
		{
			//Włącz maskę dopiero po ustawieniu niezerowej szerokości i wysokości.

			if (!Int32.TryParse(Cnf("MASK/width", "0"), out int width) || width <= 0) return;
			if (!Int32.TryParse(Cnf("MASK/height", "0"), out int height) || height <= 0) return;
			Int32.TryParse(Cnf("MASK/x", "0"), out int x); //domyślnie 0 → lewa krawędź
			Int32.TryParse(Cnf("MASK/y", "0"), out int y); //domyślnie 0 → górna krawędź

			//Zakres stron: 0 (domyślnie) → tylko 1. strona; wartość != 0 → wszystkie strony.
			Int32.TryParse(Cnf("MASK/all-pages", "0"), out int allPages);
			int lastPage = (allPages != 0) ? pdf.GetNumberOfPages() : 1;

			for (int p = 1; p <= lastPage; p++)
			{
				Rectangle box = pdf.GetPage(p).GetPageSize(); //Rozmiar liczony osobno dla każdej strony.

				//WAŻNE: używamy new PdfCanvas(pdf, p) — tak samo jak przy kodzie QR.
				//Ten konstruktor OWIJA istniejącą treść strony w q/Q, więc rysujemy zawsze
				//w DOMYŚLNEJ przestrzeni użytkownika (CTM = jednostkowa) i NA WIERZCHU nagłówka.
				//
				//Dlaczego to konieczne: treść z WebView2 zaczyna się od niezbalansowanego
				//".23999999 0 0 -.23999999 0 792 cm" (skala ~0,24 + odbicie), które BEZ owinięcia
				//"przecieka" jako CTM — bez owinięcia prostokąt byłby przeskalowany i przesunięty.
				PdfCanvas canvas = new PdfCanvas(pdf, p);

				canvas.SaveState();
				canvas.SetFillColor(iText.Kernel.Colors.ColorConstants.WHITE);
				//Argumenty: x, y, szerokość, wysokość. Początek układu w LEWYM DOLNYM rogu, y rośnie w górę.
				//y z konfiguracji to odległość od GÓRNEJ krawędzi do górnego boku maski,
				//więc dolny bok maski = wysokość_strony - y - wysokość_maski.
				canvas.Rectangle(x, box.GetHeight() - y - height, width, height);
				canvas.Fill();
				canvas.RestoreState();
				canvas.Release(); //Zwolnienie zasobów kanwy (zalecane po zakończeniu pracy).
			}
		}

	}
}
