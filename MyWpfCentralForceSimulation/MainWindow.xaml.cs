using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace MyWpfCentralForceSimulation;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window, INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    #region INotify Changed Properties  
    private string message = string.Empty;
    public string Message
    {
        get { return message; }
        set { SetField(ref message, value, nameof(Message)); }
    }
    private string output = string.Empty;
    public string Output
    {
        get { return output; }
        set
        {
            SetField(ref output, value, nameof(Output));
            ScrollOutputToEnd();
        }
    }
    #endregion

    #region Simulation Variables
    // Position der Sonne
    private double sunX = 200;
    private double sunY = 200;

    // Position der Erde
    private double earthX = 100;
    private double earthY = 100;

    // Bewegungsrichtung und Geschwindigkeit
    private double earthSpeedX = 2;
    private double earthSpeedY = 1;

    // Zeitschritt (Zeit zwischen Berechnungen)
    private double deltaTime = 1.0;

    // Timer für automatische Animation
    private DispatcherTimer? animationTimer;
    private bool isRunning = false;

    // Frame-Counter für Output (nicht bei jedem Frame ausgeben)
    private int frameCounter = 0;
    private const int OutputEveryNFrames = 20; // Nur alle 20 Frames ausgeben
    #endregion

    // Referenz zur TextBox für direkten Zugriff
    private TextBox? outputTextBox;

    /// <summary>
    /// Constructor
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;

        // TextBox-Referenz speichern nach dem Laden
        Loaded += (s, e) => FindOutputTextBox();

        // Timer initialisieren
        InitializeTimer();
    }

    /******************************/
    /*       Button Events        */
    /******************************/
    #region Button Events

    /// <summary>
    /// Button_Start_Click
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Button_Start_Click(object sender, RoutedEventArgs e)
    {
        if (!isRunning)
        {
            isRunning = true;
            animationTimer?.Start();
            Message = "Simulation gestartet";
            Output += "--- Simulation gestartet ---\n";
        }
    }

    /// <summary>
    /// Button_Stop_Click
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Button_Stop_Click(object sender, RoutedEventArgs e)
    {
        if (isRunning)
        {
            isRunning = false;
            animationTimer?.Stop();
            Message = "Simulation gestoppt";
            Output += "--- Simulation gestoppt ---\n";
        }
    }

    /// <summary>
    /// Button_Reset_Click
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Button_Reset_Click(object sender, RoutedEventArgs e)
    {
        // Simulation stoppen
        isRunning = false;
        animationTimer?.Stop();

        Message = "Reset Positions";

        // Position der Sonne
        // Sonne in die Mitte des Canvas setzen
        sunX = SimulationCanvas.ActualWidth / 2;
        sunY = SimulationCanvas.ActualHeight / 2;

        // Position der Erde
        earthX = 100;
        earthY = 100;

        // Bahnpunkte löschen
        ClearTrailDots();

        UpdatePositions();

        Output += "--- Reset ---\n";
        Output += $"Sonne: X={sunX:F0}, Y={sunY:F0}\n";
        Output += $"Erde: X={earthX:F0}, Y={earthY:F0}\n";
    }

    /// <summary>
    /// Button_Clear_Click
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Button_Clear_Click(object sender, RoutedEventArgs e)
    {
        Message = "You pressed Clear";
        Console.Beep(300, 240);

        Output = "";
    }

    /// <summary>
    /// Button_Close_Click
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Button_Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    #endregion
    /******************************/
    /*      Menu Events          */
    /******************************/
    #region Menu Events

    #endregion
    /******************************/
    /*      Other Events          */
    /******************************/
    #region Other Events

    /// <summary>
    /// MainWindow_Loaded
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        Message = "Welcome to MyWpfCentralForceSimulation";

        // Anfangspositionen setzen
        InitializePositions();
    }

    /// <summary>
    /// Lable_Message_MouseDown
    /// Clear Message
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Lable_Message_MouseDown(object sender, MouseButtonEventArgs e)
    {
        Message = "";
    }

    #endregion
    /******************************/
    /*      Other Functions       */
    /******************************/
    #region Other Functions

    /// <summary>
    /// FindOutputTextBox
    /// Findet die Output-TextBox im Visual Tree
    /// </summary>
    private void FindOutputTextBox()
    {
        // Suche alle TextBoxen im Grid
        if (Content is Grid grid)
        {
            foreach (var child in grid.Children)
            {
                if (child is TextBox tb)
                {
                    outputTextBox = tb;
                    break;
                }
            }
        }
    }

    /// <summary>
    /// InitializeTimer
    /// Initialisiert den Animations-Timer
    /// </summary>
    private void InitializeTimer()
    {
        animationTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(50) // 20 FPS (50ms pro Frame)
        };
        animationTimer.Tick += AnimationTimer_Tick;
    }

    /// <summary>
    /// AnimationTimer_Tick
    /// Wird bei jedem Timer-Tick aufgerufen
    /// </summary>
    private void AnimationTimer_Tick(object? sender, EventArgs e)
    {
        // Neue Position berechnen
        var (newX, newY) = CalculateNewPosition(earthX, earthY, earthSpeedX, earthSpeedY, deltaTime);

        earthX = newX;
        earthY = newY;

        UpdatePositions();
    }

    /// <summary>
    /// ScrollOutputToEnd
    /// Scrollt die TextBox automatisch nach unten
    /// </summary>
    private void ScrollOutputToEnd()
    {
        if (outputTextBox != null)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                outputTextBox.ScrollToEnd();
            }), System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    /// <summary>
    /// InitializePositions
    /// Setzt die Anfangspositionen von Sonne und Erde
    /// </summary>
    private void InitializePositions()
    {
        // Sonne in die Mitte
        sunX = SimulationCanvas.ActualWidth / 2;
        sunY = SimulationCanvas.ActualHeight / 2;

        // Erde links oben
        earthX = 100;
        earthY = 100;

        UpdatePositions();

        Output = "Positionen initialisiert:\n";
        Output += $"Sonne: X={sunX:F0}, Y={sunY:F0}\n";
        Output += $"Erde: X={earthX:F0}, Y={earthY:F0}\n";
        Output += $"Geschwindigkeit: vX={earthSpeedX:F1}, vY={earthSpeedY:F1}\n";
        Output += $"Zeit pro Schritt: {deltaTime:F1}\n";
    }

    /// <summary>
    /// UpdatePositions
    /// Aktualisiert die visuellen Positionen im Canvas
    /// </summary>
    private void UpdatePositions()
    {
        // Sonne positionieren (Mittelpunkt des Kreises)
        Canvas.SetLeft(Sun, sunX - Sun.Width / 2);
        Canvas.SetTop(Sun, sunY - Sun.Height / 2);

        // Erde positionieren (Mittelpunkt des Kreises)
        Canvas.SetLeft(Earth, earthX - Earth.Width / 2);
        Canvas.SetTop(Earth, earthY - Earth.Height / 2);

        // Bahnpunkt setzen (kleiner Dot an der aktuellen Position)
        AddTrailDot(earthX, earthY);

        // Nur alle N Frames ausgeben, um Performance zu sparen
        if (isRunning)
        {
            frameCounter++;
            if (frameCounter >= OutputEveryNFrames)
            {
                Output += $"Position: X={earthX:F1}, Y={earthY:F1}\n";
                frameCounter = 0;
            }
        }
        else
        {
            Output += $"Update: Erde bei X={earthX:F0}, Y={earthY:F0}\n";
        }
    }

    /// <summary>
    /// AddTrailDot
    /// Fügt einen kleinen Punkt zur Bahnspur hinzu
    /// </summary>
    /// <param name="x">X-Position der Erde</param>
    /// <param name="y">Y-Position der Erde</param>
    private void AddTrailDot(double x, double y)
    {
        // Kleiner Punkt (2x2 Pixel)
        Ellipse dot = new Ellipse
        {
            Width = 2,
            Height = 2,
            Fill = Brushes.LightBlue,
            Opacity = 0.6
        };

        // Position auf dem Canvas setzen (zentriert auf der Erde-Position)
        Canvas.SetLeft(dot, x - dot.Width / 2);
        Canvas.SetTop(dot, y - dot.Height / 2);

        // Zum Canvas hinzufügen
        SimulationCanvas.Children.Add(dot);
    }

    /// <summary>
    /// ClearTrailDots
    /// Löscht alle Bahnpunkte vom Canvas (außer Sonne und Erde)
    /// </summary>
    private void ClearTrailDots()
    {
        // Liste der zu entfernenden Elemente erstellen
        var dotsToRemove = new List<UIElement>();

        foreach (UIElement child in SimulationCanvas.Children)
        {
            // Nur Ellipsen löschen, die nicht Sonne oder Erde sind
            if (child is Ellipse ellipse && ellipse != Sun && ellipse != Earth)
            {
                dotsToRemove.Add(ellipse);
            }
        }

        // Alle gesammelten Punkte entfernen
        foreach (var dot in dotsToRemove)
        {
            SimulationCanvas.Children.Remove(dot);
        }
    }

    /// <summary>
    /// CalculateNewPosition
    /// Berechnet die neue Position basierend auf Geschwindigkeit und Zeit
    /// </summary>
    /// <param name="x">Aktuelle X-Position</param>
    /// <param name="y">Aktuelle Y-Position</param>
    /// <param name="speedX">Geschwindigkeit in X-Richtung</param>
    /// <param name="speedY">Geschwindigkeit in Y-Richtung</param>
    /// <param name="time">Zeitschritt (deltaTime)</param>
    /// <returns>Tuple mit neuer (X, Y) Position</returns>
    private (double newX, double newY) CalculateNewPosition(double x, double y, double speedX, double speedY, double time)
    {
        // Einfache lineare Bewegung: neue Position = alte Position + Geschwindigkeit * Zeit
        double newX = x + speedX * time;
        double newY = y + speedY * time;

        return (newX, newY);
    }

    /// <summary>
    /// SetField
    /// for INotify Changed Properties
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="field"></param>
    /// <param name="value"></param>
    /// <param name="propertyName"></param>
    /// <returns></returns>
    protected bool SetField<T>(ref T field, T value, string propertyName)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
    private void OnPropertyChanged(string p)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
    }

    #endregion
}