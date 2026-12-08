using System;
using System.Collections.Generic;
using System.Configuration;
using System.Drawing;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml;


namespace Stamper
{
	internal partial class Program
	{
		private const string ScreenHeader = "Program nanoszący kody QR faktur KSeF na wskazane pliki PDF. Wersja {0}. Autor: Witold Jaworski, 2023-2025.\nUdostępniony na licencji AGPLv3 (por. https://www.gnu.org/licenses/agpl-3.0.txt).";

		private const string UsageDetails = @"
			Argumenty :

			'<cmd>' [config 'ścieżka do pliku *.xml z konfiguracją'] [options flaga[;flaga]] [sid 'identyfikator']
			
			gdzie:
			<cmd>    - scieżka do plik poleceń. Opis formatu - patrz poniżej. To musi być pierwszy argument programu
			config   - opcja, pozwalająca wskazać alternatywny plik *.xml z konfiguracją programu
			source   - opcjonalna ścieżka do źródłowych plików PDF (do 'ostemplowania'). Nadpisuje tę z pliku konfiguracji
			result   - opcjonalna ścieżka na wynikowe pliki PDF ('ostemplowane'). Nadpisuje tę z pliku konfiguracji
			ccopy    - opcjonalna dodatkowa ścieżka na wynikowe pliki PDF (duplikaty plików kopiowanych do <result>)
			options  - opcjonalna lista pojedynczych flag, rozdzielanych średnikami.
			sid      - opcja, unikalny identyfikator tego przebiegu. Wykorzystywany przez program wywołujący 
			           do śledzenia postępu zadania.

			Ścieżki można podawać jako absolutne lub względne (względem pliku *.exe). 
			Można w nich stosować nazwy zmiennych środowiskowych, np %Temp% albo %AppData%
			Jeżeli zawierają spacje - można je ująć w cudzysłów ('..').
			
			Przykładowe wywołanie:

			Stamper.exe '../../Inbox/cmd.txt' options verbose sid 23493949

			Plik poleceń programu to plik tekstowy rozdzielany znakami tabulacji, w którym każda linia zawiera polecenie 
			'ostemplowania' kodami QR pojedynczego pliku PDF. Zawartość pojedynczej linii pliku poleceń:
			<Plik PDF>	- nazwa pliku *.pdf, BEZ ścieżki (ta jest podana jako <source> w pliku konfiguracji)
			<url QR I>	- tekst linku do zakodowania w kodzie QR faktury ('kod QR I')
			<nr KSeF> | OFFLINE - numer KSeF nadany fakturze, lub stały tekst 'OFFLINE', gdy go nie ma.
			[url QR II] - występuje tylko wtedy, gdy poprzedni element w wierszu = 'OFFLINE'.
			              Tekst linku do zakodowania w kodzie QR certyfikatu ('kod QR II')
			";
		
		private const int PixelsPerQRdot = 10; //liczba pikseli na elementarny kwadrat kodu QR - im większa, tym lepsza "skalowalność" obrazu i nieco większy rozmiar pliku
		private const string ConfigFileName = "Stamper.xml"; //ścieżka do domyślnego pliku z konfiguracją programu

		//teksty, które występują w więcej niż jednym miejscu lepiej mieć jako stałe:
		private const string F_VERBOSE = "verbose";
		private const string OFFLINE = "OFFLINE"; //występuje w pliku poleceń zamiast numeru KSeF

		//Pola klasy (efektywnie - zmienne globalne)
		private static readonly XmlDocument config = new XmlDocument();
		private static Args progArgs;
		private static StepfileLogger log;
		static int Main(string[] args)
		{
			Console.WriteLine(String.Format(ScreenHeader, ProgramVersion()));
			//Jak nie ma pierwszego argumentu - to przedstaw się i do widzenia.
			if (args.Length < 1)
			{
				Console.WriteLine(UsageDetails.Replace("\t", " ").Replace("'","\"")); //tabulacje na spacje, aby powstał margines od krawędzi okna CLI
				return -1;
			}

			try
			{
				progArgs = new Args(args); //Najpierw porzadek z argumentami:
										   //Uwzględnij ewentualną zmianę tej ścieżki w argumentach programu:
				if (!progArgs.TryGetValue("config", out string configPath)) 
															configPath = AppContext.BaseDirectory + ConfigFileName;
				//Załaduj konfigurację..
				config.Load(FullPath(configPath));		

				if (!progArgs.TryGetValue("source", out string srcPath))
															srcPath = Cnf("source");

				if (!progArgs.TryGetValue("result", out string dstPath))
															dstPath = Cnf("result");
				
				if (!progArgs.TryGetValue("ccopy", out string copyPath))
															copyPath = Cnf("ccopy",String.Empty); //Ścieżka opcjonalna

				//ewentualne opcje programu z linii poleceń (mogą być puste)
				if (!progArgs.TryGetValue("options", out string options)) options = "";
				options = options.Trim().ToLower();
				
				//ewentualny identyfikator sesji dla loggera:
				if (!progArgs.TryGetValue("sid", out string sid)) sid = "";


				//Zainicjalizuj logger
				log = new StepfileLogger(Cnf("stepfiles",""), sid, Cnf("encoding", "utf-8"));

				//Przetwórz plik z poleceniami:
				Boolean.TryParse(Cnf("RemoveSourcePdf", "false"), out bool removeSourcePdf); //Domyślnie - tylko czytamy źródłowe Pdf (nie usuwamy po przetworzeniu)
				srcPath = FullPath(srcPath);
				dstPath = FullPath(dstPath);
				if (copyPath != String.Empty) copyPath = FullPath(copyPath);

				var commands = File.ReadAllLines(FullPath(progArgs["cmd"]), Encoding.GetEncoding(Cnf("encoding", "utf-8")));
				
				//Ustal, jakie kroki mają być wykonane dla każdej faktury:
				Steps opRequest = Steps.Stamped; //To jest zawsze wymagane
				if (copyPath != String.Empty && !SamePath(copyPath, dstPath)) opRequest |= Steps.Copied;
				//Nie wolno usuwać pliku źródłowego, jeżeli w jego miejscu jest już plik wynikowy lub jego druga kopia:
				if (removeSourcePdf && !SamePath(srcPath, dstPath) && !SamePath(srcPath, copyPath)) opRequest |= Steps.Deleted;

				int total = 0;   //liczba wszystkich faktur z pliku poleceń
				int stamped = 0; //liczba faktur "ostemplowanych"

				foreach (var line in commands)
				{
					if (String.IsNullOrWhiteSpace(line)) continue; //Pomijaj puste linie

					var item = Array.ConvertAll(line.Split('\t'), s => s.Trim()); //Pojedyncza linia, podzielona na elementy
					Steps opStatus = Steps.None; //Kroki wykonane dla tej faktury
					Exception error = null;
					total++;
					try
					{
						CheckItem(item);
						//Kolejność kroków musi być taka sama, jak kolejność bitów w Steps (zakłada to LogStepResults):
						Stamp($"{srcPath}\\{item[0]}", $"{dstPath}\\{item[0]}", item);
						opStatus |= Steps.Stamped;
						stamped++;

						if (opRequest.HasFlag(Steps.Copied)) //skopiuj "na bok"
						{
							File.Copy($"{dstPath}\\{item[0]}", $"{copyPath}\\{item[0]}", overwrite: true);
							opStatus |= Steps.Copied;
						}

						if (opRequest.HasFlag(Steps.Deleted))
						{
							File.Delete($"{srcPath}\\{item[0]}");
							opStatus |= Steps.Deleted;
						}
					}
					catch (Exception e)
					{
						error = e;
					}
					//Jedyne miejsce zapisu do loga: plik *.done nie może się pojawić dwa razy, bo to zaburza pracę Connectora
					LogStepResults(item, opRequest, opStatus, copyPath, error, options.Contains(F_VERBOSE));
				}
				if (options.Contains(F_VERBOSE)) Console.WriteLine("Przetwarzanie zakończone");
				return (total > 0 && stamped == 0) ? 1 : 0; //1, gdy nie udało się "ostemplować" żadnej faktury
			}
			catch (Exception e) 
			{
				Console.WriteLine("Błąd krytyczny podczas przetwarzania:");
				Console.WriteLine(e);
				return -1;	
			}
		}

		//Kroki przetwarzania pojedynczej faktury, w kolejności wykonywania
		[Flags]
		private enum Steps
		{
			None = 0,
			Stamped = 1, //utworzony plik wynikowy (w <result>)
			Copied = 2,  //utworzona druga kopia (w <ccopy>)
			Deleted = 4  //usunięty plik źródłowy (z <source>)
		}

		//Sprawdza, czy linia pliku poleceń jest kompletna. Jeżeli nie - zgłasza wyjątek
		//Argumenty:
		//	item: elementy linii pliku poleceń
		private static void CheckItem(string[] item)
		{
			if (item[0] == "") throw new FormatException("Brak nazwy pliku PDF w linii pliku poleceń");
			if (item.Length < 2 || item[1] == "") throw new FormatException("Brak linku do weryfikacji faktury (kod QR I)");
			if (item.Length < 3 || item[2] == "") throw new FormatException($"Brak numeru KSeF (lub tekstu '{OFFLINE}')");
			if (IsOffline(item) && (item.Length < 4 || item[3] == ""))
				throw new FormatException($"Brak linku do weryfikacji certyfikatu (kod QR II), wymaganego dla faktury {OFFLINE}");
		}

		//Zwraca true, jeżeli faktura nie ma jeszcze numeru KSeF (i wymaga kodu QR certyfikatu)
		private static bool IsOffline(string[] item)
		{
			return item[2].Equals(OFFLINE, StringComparison.OrdinalIgnoreCase);
		}

		//Zapisuje do loga (i na konsolę) wynik przetworzenia pojedynczej faktury
		//Argumenty:
		//	item:		elementy linii pliku poleceń (mogą być niekompletne, jeżeli faktury nie "ostemplowano")
		//	opRequest:	kroki, które miały być wykonane
		//	opStatus:	kroki, które zostały wykonane
		//	copyPath:	folder na drugie kopie plików wynikowych
		//	error:		wyjątek, który przerwał przetwarzanie (null, gdy go nie było)
		//	verbose:	true, gdy potwierdzać na konsoli każdą "ostemplowaną" fakturę
		//Jeżeli powstał plik wynikowy, to wynikiem jest zawsze *.done: niepowodzenie pozostałych kroków to tylko ostrzeżenia.
		//Procedura nie zgłasza wyjątków, aby błąd zapisu loga nie przerwał przetwarzania kolejnych faktur
		private static void LogStepResults(string[] item, Steps opRequest, Steps opStatus, string copyPath, Exception error, bool verbose)
		{
			try
			{
				if (!opStatus.HasFlag(Steps.Stamped))
				{
					Console.WriteLine($"\nBłąd podczas przetwarzania '{item[0]}':\n{error}\n\nKontynuacja przetwarzania...\n");
					log.LogFailure(item[0], error.Message);
					return;
				}

				if (verbose) Console.WriteLine($"Oznaczono: {item[0]}\t{item[2]}");

				string message = $"Oznaczono kodem QR dla '{item[2]}'";
				if (opStatus.HasFlag(Steps.Copied)) message += $"\r\nDrugą kopię umieszczono w '{copyPath}'";

				//Pierwszy z brakujących kroków to ten, który się nie powiódł. Następnych już nie próbowano wykonać.
				Steps missing = opRequest & ~opStatus;
				string warnings = "";
				if (missing.HasFlag(Steps.Copied))
					warnings += $"\r\nUWAGA: nie udało się umieścić drugiej kopii w '{copyPath}': {error.Message}";
				if (missing.HasFlag(Steps.Deleted))
					warnings += missing.HasFlag(Steps.Copied) ? "\r\nUWAGA: nie usunięto pliku źródłowego (krok pominięty)"
															  : $"\r\nUWAGA: nie udało się usunąć pliku źródłowego: {error.Message}";

				if (warnings != "") Console.WriteLine($"{item[0]}:{warnings}");
				log.LogSuccess(item[0], message + warnings);
			}
			catch (Exception e)
			{
				Console.WriteLine($"\nBłąd podczas zapisu do loga wyniku dla '{item[0]}':\n{e}\n");
			}
		}

		//Zwraca true, jeżeli obydwie ścieżki (pełne, z FullPath()) są takie same
		//Nie rozpozna tego samego folderu, zapisanego na dwa sposoby (np. dysk sieciowy i \\serwer\udział)
		private static bool SamePath(string path1, string path2)
		{
			return String.Equals(path1, path2, StringComparison.OrdinalIgnoreCase);
		}

		//Zwraca numer wersji programu
		private static string ProgramVersion()
		{
			System.Reflection.Assembly assembly = System.Reflection.Assembly.GetExecutingAssembly();
			System.Diagnostics.FileVersionInfo info = System.Diagnostics.FileVersionInfo.GetVersionInfo(assembly.Location); //GetVersionInfo(assembly.CodeBase.Replace("file:///", ""))
			return info.FileVersion.ToString();
		}

		//Zwraca zawsze pełną ścieżkę - do rozwinięcia ew. ścieżek względem położenia programu
		//Argumenty:
		//  path: ścieżka, która może być względna
		//Ścieżki względne "urealnia" od folderu programu
		static public string FullPath(string path)
		{
			if (path.EndsWith("\\")) path = path.Substring(0, path.Length - 1); //Usuń ewentualny backslash z końca
			path = Environment.ExpandEnvironmentVariables(path);    //Aby można było stosować %temp%
			if (System.IO.Path.IsPathRooted(path) == false) path = AppContext.BaseDirectory + path;
			return Path.GetFullPath(path);
		}

		//Lista argumentów programu
		internal class Args : Dictionary<string, string> //Skrót, by nie pisał długich list argumentów
		{
			public Args(string[] values) : base()
			{
				this.Add("cmd", values[0]); //Ścieżka do pliku poleceń zawsze będzie pod kluczem "cmd"
				//Pozostałe argumenty musza mieć nazwy:
				for (int i = 1; i < values.Length - 1; i += 2)
				{
					this.Add(values[i], values[i + 1]);
				}
			}
		}

		//Skrót do odwoływania się do pól konfiguracji programu
		//Argumenty:
		//  xpath: wyrażenie xpath, wybierające pojedynczy element
		//	defaultValue: jeżeli podany (!= null), funkcja nie zgłasza błędu tylko podaje tę wartość
		//Procedura zgasza wyjątek, gdy nie znalazła wskazanego węzła
		static private string Cnf(string xpath, string defaultValue = null)
		{
			var result = config.DocumentElement.SelectSingleNode(xpath);
			if (result == null)
			{
				if (defaultValue == null)
				{
#pragma warning disable CS0618 // Jakiś błędne ostrzeżenie o przestarzałej klasie - a klasa podana jako następca nie istnieje
					throw new ConfigurationException("Could not find node '" + xpath + "' in the configuration file ('" + ConfigFileName + "')");
#pragma warning restore CS0618 // Type or member is obsolete
				}
				else  
					return defaultValue; 
			}
			else
				return result.InnerText;
		}

	}
}
