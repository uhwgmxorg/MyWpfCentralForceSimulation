# MyWpfCentralForceSimulation - AI Coding Agent Instructions

## Projektziel

Diese Anwendung simuliert das physikalische Zweikörperproblem (zentrale Kraft, z.B. Gravitation) und visualisiert die Bewegung der Körper in einer WPF-Oberfläche.

## Funktionsumfang

- Starten, Stoppen und Zurücksetzen der Simulation über Buttons
- Visualisierung der Sonne und Erde auf einem Canvas
- Anzeige der aktuellen Positionen und Geschwindigkeiten im Output-Bereich
- Automatische oder manuelle Aktualisierung der Simulation
- Anzeige der Bahnspur der Erde
- Anpassbare Simulationsparameter (z.B. Geschwindigkeit, Zeitintervall)

## Physikalisches Modell

- Es wird das Gravitationsgesetz für zwei Punktmassen verwendet:
  - \( F = G \cdot \frac{m_1 m_2}{r^2} \)
- Die Bewegung wird aktuell mit einem einfachen expliziten Euler-Verfahren berechnet.
- Vereinfachungen:
  - Die Sonne ist stationär im Mittelpunkt (keine Rückwirkung)
  - Keine weiteren Störkräfte oder Körper

## Architekturüberblick

- **MainWindow.xaml/.cs**: Enthält UI-Logik, Event-Handling und die Hauptsimulationsschleife
- **SimulationCanvas**: Canvas zur Darstellung der Körper und Bahnspuren
- **Output-Textbox**: Zeigt Status- und Debug-Ausgaben an
- **DispatcherTimer**: Steuert die Simulationsschritte und Animation

## UI-Elemente

- **Canvas**: Darstellung von Sonne, Erde und Bahnspur
- **Buttons**: Start, Stop, Reset, Clear, Close
- **Textbox**: Für Ausgaben und Statusmeldungen
- **Label**: Für Nachrichten an den Benutzer

## Erweiterungsmöglichkeiten

- Unterstützung für mehrere Körper (n-Körper-Problem)
- Auswahl verschiedener numerischer Integrationsverfahren (z.B. Runge-Kutta)
- Anpassbare Massen und Anfangsbedingungen über das UI
- Anzeige von Energie und Impuls
- Export der Simulationsdaten

## Hinweise für AI Coding Agents

- Halte dich an das MVVM-Light Pattern, falls weitere Logik ausgelagert wird.
- Neue Features sollten die bestehende UI-Struktur respektieren.
- Physikalische Berechnungen sollten klar dokumentiert und ggf. in eigene Klassen ausgelagert werden.
- UI-Änderungen möglichst über Data Binding und PropertyChanged-Events realisieren.

## Beispiel-Prompts

- "Füge einen Button hinzu, um die Masse der Erde zu ändern."
- "Implementiere eine Runge-Kutta-Integration für die Bewegungsgleichungen."
- "Zeige die Gesamtenergie der Simulation im UI an."
- "Ermögliche das Setzen der Anfangsgeschwindigkeit per UI."
