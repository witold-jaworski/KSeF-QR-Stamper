using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using QRCoder;

namespace Stamper
{


	//Metody związane bezpośrednio z modyfikacją pliku PDF i tworzeniem kodu QR
	//Uwaga: XGraphics liczy współrzędne od LEWEGO GÓRNEGO narożnika strony (tak samo, jak plik konfiguracji)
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
				using (PdfDocument pdf = PdfReader.Open(srcPath, PdfDocumentOpenMode.Modify))
				{
					MaskDate(pdf); //Ewentualne zasłonięcie daty/godziny w nagłówku. Przed kodami QR, aby ich nie zasłonić

					PlaceQR("INVOICE", pdf, item[1], item[2]); //Kod QR I - zawsze
					if (IsOffline(item))
						PlaceQR("CERTIFICATE", pdf, item[3], "CERTYFIKAT"); //Kod QR II - gdy OFFLINE.

					pdf.Save(tmpPath);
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

		//Umieszcza na stronie kod QR wraz z etykietą
		//Argumenty:
		//	QrType:		nazwa sekcji konfiguracji: "INVOICE" lub "CERTIFICATE"
		//	pdf:		modyfikowany dokument
		//	QRtext:		wyrażenie, które ma być zakodowane w kodzie QR
		//	label:		etykieta, umieszczana pod kodem QR
		private static void PlaceQR(string QrType, PdfDocument pdf, string QRtext, string label)
		{
			Int32.TryParse(Cnf($"{QrType}/last-page"), out int lastPage);

			int QRsize = Int32.Parse(Cnf($"{QrType}/QR/size"));
			int x = Int32.Parse(Cnf($"{QrType}/QR/x"));
			int y = Int32.Parse(Cnf($"{QrType}/QR/y"));

			if (lastPage < 0) //Dodaj nową stronę
			{
				PdfPage added = pdf.AddPage();
				added.Size = PageSize.A4;
				using (XGraphics gfx = XGraphics.FromPdfPage(added))
					gfx.DrawString("Krajowy System e-Faktur:", CreateFont("Helvetica", 12), XBrushes.Black, 36, 53);
			}

			PdfPage page = pdf.Pages[lastPage != 0 ? pdf.PageCount - 1 : 0];

			//Append: XGraphics rysuje NA WIERZCHU istniejącej treści strony, po owinięciu jej w q/Q (por. uwagi w MaskDate)
			using (XGraphics gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append))
			using (System.Drawing.Bitmap bitmap = CreateQRCode(QRtext))
			using (XImage code = XImage.FromGdiPlusImage(bitmap))
			{
				code.Interpolate = false; //Bez wygładzania: krawędzie kodu QR mają być ostre
				gfx.DrawImage(code, x, y, QRsize, QRsize);

				int points = Int32.Parse(Cnf($"{QrType}/label/points"));
				int yoffset = Int32.Parse(Cnf($"{QrType}/label/yoffset"));
				XFont font = CreateFont(Cnf($"{QrType}/label/font"), points);

				//Dolna krawędź etykiety jest stała: gdy tekst ma kilka linii, to "rośnie" w górę.
				List<string> lines = WrapLabel(gfx, font, label, QRsize);
				double lineHeight = points * LabelLeading;
				double bottom = y + QRsize + points + yoffset;
				double top = bottom - lines.Count * lineHeight;
				for (int i = 0; i < lines.Count; i++)
					gfx.DrawString(lines[i], font, XBrushes.Black, x + QRsize / 2.0, bottom - (lines.Count - 1 - i) * lineHeight - points * LabelDescent, XStringFormats.BaseLineCenter);

				XRect link = gfx.Transformer.WorldToDefaultPage(new XRect(x, top, QRsize, bottom - top));
				page.AddWebLink(new PdfRectangle(link), QRtext).Flags = PdfSharp.Pdf.Annotations.PdfAnnotationFlags.Print;
			}
		}

		private const double LabelLeading = 1.5; //wysokość linii etykiety (wielokrotność rozmiaru czcionki)
		private const double LabelDescent = 0.4375; //odległość linii bazowej od dolnej krawędzi linii (j.w.)

		//Dzieli etykietę na linie, mieszczące się w podanej szerokości. Dzieli po spacjach i myślnikach (numer KSeF)
		//Argumenty:
		//	gfx, font:	do wyznaczenia szerokości tekstu
		//	text:		tekst etykiety
		//	width:		dostępna szerokość, w pt
		private static List<string> WrapLabel(XGraphics gfx, XFont font, string text, double width)
		{
			var lines = new List<string>();
			string line = "";
			foreach (string part in System.Text.RegularExpressions.Regex.Split(text, @"(?<=[-\s])"))
			{
				if (line != "" && gfx.MeasureString((line + part).TrimEnd(), font).Width > width)
				{
					lines.Add(line.TrimEnd());
					line = "";
				}
				line += part;
			}
			lines.Add(line.TrimEnd());
			return lines;
		}

		//Zwraca czcionkę o podanej nazwie i rozmiarze
		//Argumenty:
		//	name:	nazwa standardowej czcionki PDF (np. "Helvetica-Bold", "Times-Italic") lub czcionki Windows (np. "Verdana-Bold")
		//	points:	rozmiar
		//PDFsharp osadza w pliku czcionki Windows, więc standardowe czcionki PDF są zastępowane ich odpowiednikami
		private static XFont CreateFont(string name, double points)
		{
			string[] parts = name.Trim().Split(new[] { '-' }, 2);
			string family = parts[0];
			string variant = parts.Length > 1 ? parts[1].ToLower() : "";

			switch (family.ToLower())
			{
				case "helvetica": family = "Arial"; break;
				case "courier": family = "Courier New"; break;
				case "times": family = "Times New Roman"; break;
			}

			XFontStyleEx style = XFontStyleEx.Regular;
			if (variant.Contains("bold")) style |= XFontStyleEx.Bold;
			if (variant.Contains("oblique") || variant.Contains("italic")) style |= XFontStyleEx.Italic;
			return new XFont(family, points, style);
		}

		//Zwraca tekst przetworzony na obraz kodu QR
		//Argumenty:
		//	text:	tekst, który ma być zakodowany w kodzie QR
		//Procedura pomocnicza, dodana dla większej czytelności kodu
		private static System.Drawing.Bitmap CreateQRCode(string text)
		{
			using (QRCodeGenerator codeGenerator = new QRCodeGenerator())
			using (QRCodeData codeData = codeGenerator.CreateQrCode(text, QRCodeGenerator.ECCLevel.Q))
			using (QRCode code = new QRCode(codeData))
				return code.GetGraphic(PixelsPerQRdot);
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
			int count = (allPages != 0) ? pdf.PageCount : 1;

			for (int p = 0; p < count; p++)
			{
				//WAŻNE: opcja Append OWIJA istniejącą treść strony w q/Q, więc rysujemy zawsze
				//w DOMYŚLNEJ przestrzeni użytkownika (CTM = jednostkowa) i NA WIERZCHU nagłówka.
				//
				//Dlaczego to konieczne: treść z WebView2 zaczyna się od niezbalansowanego
				//".23999999 0 0 -.23999999 0 792 cm" (skala ~0,24 + odbicie), które BEZ owinięcia
				//"przecieka" jako CTM — bez owinięcia prostokąt byłby przeskalowany i przesunięty.
				using (XGraphics gfx = XGraphics.FromPdfPage(pdf.Pages[p], XGraphicsPdfPageOptions.Append))
					gfx.DrawRectangle(XBrushes.White, x, y, width, height);
			}
		}

	}
}
