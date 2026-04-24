using System.ComponentModel;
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
        set { SetField(ref output, value, nameof(Output)); }
    }
    #endregion

    #region Simulation Variables
    // Physikalische Konstanten
    private const double G = 6.674e-11;  // Gravitationskonstante (m³ kg?¹ s?²)

    // Massen (kg)
    private double sunMass = 1.989e30;      // Masse der Sonne
    private double earthMass = 5.972e24;    // Masse der Erde

    // Position und Geschwindigkeit (in Metern, wird auf Pixel skaliert)
    private double earthX;
    private double earthY;
    private double velocityX;
    private double velocityY;

    // Simulationsparameter
    private double timeStep = 3600.0;       // Zeitschritt (1 Stunde in Sekunden)
    private double scaleFactor = 1.0e9;     // Skalierungsfaktor: 1 Pixel = 1 Mrd. Meter
    private bool isSimulationRunning = false;

    // Sonne Position (Zentrum)
    private double sunX;
    private double sunY;
    #endregion

    /// <summary>
    /// Constructor
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;

        CompositionTarget.Rendering += CompositionTarget_Rendering;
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
        isSimulationRunning = true;
        Message = "Simulation started";
    }

    /// <summary>
    /// Button_Stop_Click
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Button_Stop_Click(object sender, RoutedEventArgs e)
    {
        isSimulationRunning = false;
        Message = "Simulation stopped";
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
        InitializeSimulation();
    }

    /// <summary>
    /// CompositionTarget_Rendering
    /// Wird bei jedem Frame aufgerufen für flüssige Animation
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void CompositionTarget_Rendering(object? sender, EventArgs e)
    {
        if (isSimulationRunning)
        {
            UpdateSimulation();
        }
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
    /// InitializeSimulation
    /// Initialisiert die Simulation mit Startbedingungen
    /// </summary>
    private void InitializeSimulation()
    {
        // Sonne in der Mitte des Canvas positionieren
        sunX = SimulationCanvas.ActualWidth / 2;
        sunY = SimulationCanvas.ActualHeight / 2;

        Canvas.SetLeft(Sun, sunX - Sun.Width / 2);
        Canvas.SetTop(Sun, sunY - Sun.Height / 2);

        // Erde: Startposition bei ca. 150 Mio. km (1 AU)
        double initialDistance = 1.496e11;  // 1 AU in Metern
        earthX = initialDistance;
        earthY = 0;

        // Kreisbahngeschwindigkeit berechnen: v = sqrt(G * M / r)
        double v0 = Math.Sqrt(G * sunMass / initialDistance);
        velocityX = 0;
        velocityY = v0;  // Tangentialgeschwindigkeit

        UpdateEarthPosition();

        Output = $"Simulation initialized:\n";
        Output += $"Earth distance: {initialDistance / 1e9:F2} Mio. km\n";
        Output += $"Initial velocity: {v0 / 1000:F2} km/s\n";
        Output += $"Scale: 1 pixel = {scaleFactor / 1e9} Mio. km\n";
    }

    /// <summary>
    /// UpdateSimulation
    /// Berechnet die Gravitationskraft und aktualisiert Position
    /// </summary>
    private void UpdateSimulation()
    {
        // Abstand zwischen Erde und Sonne berechnen
        double dx = earthX;
        double dy = earthY;
        double distance = Math.Sqrt(dx * dx + dy * dy);

        // Gravitationskraft: F = G * m1 * m2 / r²
        double force = G * sunMass * earthMass / (distance * distance);

        // Beschleunigung: a = F / m
        double acceleration = force / earthMass;

        // Beschleunigungsrichtung (zur Sonne hin)
        double ax = -acceleration * dx / distance;
        double ay = -acceleration * dy / distance;

        // Geschwindigkeit aktualisieren (Euler-Verfahren)
        velocityX += ax * timeStep;
        velocityY += ay * timeStep;

        // Position aktualisieren
        earthX += velocityX * timeStep;
        earthY += velocityY * timeStep;

        UpdateEarthPosition();
    }

    /// <summary>
    /// UpdateEarthPosition
    /// Aktualisiert die Position der Erde auf dem Canvas
    /// </summary>
    private void UpdateEarthPosition()
    {
        // Position auf Canvas-Koordinaten skalieren
        double screenX = sunX + earthX / scaleFactor;
        double screenY = sunY + earthY / scaleFactor;

        Canvas.SetLeft(Earth, screenX - Earth.Width / 2);
        Canvas.SetTop(Earth, screenY - Earth.Height / 2);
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