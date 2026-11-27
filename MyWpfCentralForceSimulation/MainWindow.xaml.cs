using System.ComponentModel;
using System.Diagnostics;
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
using System.Globalization;
using NCalc;
using System.Text.RegularExpressions;


namespace MyWpfCentralForceSimulation;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window, INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private const string DefaultEarthV0Input = "2.24";
    private const string DefaultSunMassInput = "5000";
    private const string DefaultEarthMassInput = "1";
    private const string DefaultGammaInput = "1";
    private const string DefaultForceFormulaInput = "Gama*((m1*m2)/(r^2))";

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

    private string earthV0Input = DefaultEarthV0Input;
    public string EarthV0Input
    {
        get { return earthV0Input; }
        set { SetField(ref earthV0Input, value, nameof(EarthV0Input)); }
    }

    private string sunMassInput = DefaultSunMassInput;
    public string SunMassInput
    {
        get { return sunMassInput; }
        set { SetField(ref sunMassInput, value, nameof(SunMassInput)); }
    }

    private string earthMassInput = DefaultEarthMassInput;
    public string EarthMassInput
    {
        get { return earthMassInput; }
        set { SetField(ref earthMassInput, value, nameof(EarthMassInput)); }
    }

    private string gammaInput = DefaultGammaInput;
    public string GammaInput
    {
        get { return gammaInput; }
        set { SetField(ref gammaInput, value, nameof(GammaInput)); }
    }

    private string forceFormulaInput = DefaultForceFormulaInput;
    public string ForceFormulaInput
    {
        get { return forceFormulaInput; }
        set { SetField(ref forceFormulaInput, value, nameof(ForceFormulaInput)); }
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

    // Physikalische Parameter
    private double gamma = 1.0;
    private double sunMass = 5000;
    private double earthMass = 1;
    private NCalc.Expression? forceExpression;

    // Fester Abstand Erde-Sonne für die automatische Kreisbahn-Berechnung
    private const double OrbitRadius = 150;

    // Zeitschritt (Zeit zwischen Berechnungen)
    // Wird dynamisch aus der tatsächlich vergangenen Zeit pro Frame berechnet
    // (siehe CompositionTarget.Rendering), daher nur noch Skalierungsfaktor.
    private const double TimeScale = 20.0;

    // Rendering-synchrone Animation (statt DispatcherTimer) für flüssige Bewegung
    private readonly Stopwatch animationStopwatch = new();
    private bool isRunning = false;

    // Frame-Counter für Output (nicht bei jedem Frame ausgeben)
    private int frameCounter = 0;
    private const int OutputEveryNFrames = 20; // Nur alle 20 Frames ausgeben

    // Bahnspur-Begrenzung, um Performanceverlust bei langer Laufzeit zu vermeiden
    private readonly Queue<Ellipse> trailDots = new();
    private const int MaxTrailDots = 1000;

    // Drag & Drop für Anfangsbedingungen
    private bool isDragging;
    private Ellipse? draggedBody;
    private double dragOffsetX;
    private double dragOffsetY;

    // Verhindert Message-Spam bei wiederholten Formel-Auswertungsfehlern
    private bool formulaErrorShown;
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
            formulaErrorShown = false;

            if (!TryParseMasses(out double parsedSunMass, out double parsedEarthMass))
            {
                Message = "Ungültige Masse";
                Output += "Bitte m1 und m2 als positive Zahlen eingeben.\n";
                return;
            }

            if (!TryParseGamma(out double parsedGamma))
            {
                Message = "Ungültiges Gamma";
                Output += "Bitte Gama als positive Zahl eingeben.\n";
                return;
            }

            sunMass = parsedSunMass;
            earthMass = parsedEarthMass;
            gamma = parsedGamma;

            if (!TryInitializeForceExpression())
            {
                Message = "Ungültige Formel";
                Output += "Formel F konnte nicht initialisiert werden. Beispiel: Gama*((m1*m2)/(r^2))\n";
                return;
            }

            if (!TryParseV0(out double v0))
            {
                Message = "Ungültiger V0-Wert";
                Output += "Bitte V0 als Zahl eingeben (z.B. 2.24 oder 2,24).\n";
                return;
            }

            if (!ApplyTangentialVelocity(v0))
            {
                Message = "V0 konnte nicht gesetzt werden";
                Output += "Erde und Sonne sind zu nah beieinander für Tangentialrichtung.\n";
                return;
            }

            isRunning = true;
            animationStopwatch.Restart();
            CompositionTarget.Rendering += CompositionTarget_Rendering;
            Message = "Simulation gestartet";
            Output += "--- Simulation gestartet ---\n";
            Output += $"m1={sunMass:F3}, m2={earthMass:F3}, gamma={gamma:F2}\n";
            Output += $"Formel F: {ForceFormulaInput}\n";
            Output += $"V0 gesetzt: {v0:F2} | vX={earthSpeedX:F2}, vY={earthSpeedY:F2}\n";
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
            CompositionTarget.Rendering -= CompositionTarget_Rendering;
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
        CompositionTarget.Rendering -= CompositionTarget_Rendering;

        Message = "Reset Positions";

        // Position der Sonne
        // Sonne in die Mitte des Canvas setzen
        sunX = SimulationCanvas.ActualWidth / 2;
        sunY = SimulationCanvas.ActualHeight / 2;

        // Position der Erde
        earthX = 100;
        earthY = 100;

        // Startwerte für Eingaben zurücksetzen
        EarthV0Input = DefaultEarthV0Input;
        SunMassInput = DefaultSunMassInput;
        EarthMassInput = DefaultEarthMassInput;
        GammaInput = DefaultGammaInput;
        ForceFormulaInput = DefaultForceFormulaInput;

        // Interne Simulationswerte zurücksetzen
        TryParseMasses(out sunMass, out earthMass);
        TryParseGamma(out gamma);
        TryInitializeForceExpression();
        if (TryParseV0(out double resetV0))
        {
            ApplyTangentialVelocity(resetV0);
        }

        // Bahnpunkte löschen
        ClearTrailDots();

        UpdatePositions();

        Output += "--- Reset ---\n";
        Output += $"Sonne: X={sunX:F0}, Y={sunY:F0}\n";
        Output += $"Erde: X={earthX:F0}, Y={earthY:F0}\n";
    }

    /// <summary>
    /// Button_CircularOrbit_Click
    /// Setzt Position und V0 der Erde so, dass eine exakte Kreisbahn entsteht:
    /// v0 = sqrt(gamma * m1 / r)
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Button_CircularOrbit_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParseMasses(out double parsedSunMass, out double parsedEarthMass))
        {
            Message = "Ungültige Masse";
            Output += "Bitte m1 und m2 als positive Zahlen eingeben.\n";
            return;
        }

        if (!TryParseGamma(out double parsedGamma))
        {
            Message = "Ungültiges Gamma";
            Output += "Bitte Gama als positive Zahl eingeben.\n";
            return;
        }

        isRunning = false;
        CompositionTarget.Rendering -= CompositionTarget_Rendering;

        sunMass = parsedSunMass;
        earthMass = parsedEarthMass;
        gamma = parsedGamma;

        if (!TryInitializeForceExpression())
        {
            Message = "Ungültige Formel";
            Output += "Formel F konnte nicht initialisiert werden. Beispiel: Gama*((m1*m2)/(r^2))\n";
            return;
        }

        // Sonne in die Mitte des Canvas setzen
        sunX = SimulationCanvas.ActualWidth / 2;
        sunY = SimulationCanvas.ActualHeight / 2;

        // Erde in festem Radius rechts von der Sonne platzieren
        earthX = sunX + OrbitRadius;
        earthY = sunY;

        // Kreisbahn-Geschwindigkeit berechnen: v0 = sqrt(gamma * m1 / r)
        double v0 = Math.Sqrt(gamma * sunMass / OrbitRadius);
        EarthV0Input = v0.ToString("0.####", CultureInfo.CurrentCulture);

        ApplyTangentialVelocity(v0);

        ClearTrailDots();
        UpdatePositions();

        Message = "Kreisbahn gesetzt";
        Output += "--- Kreisbahn ---\n";
        Output += $"r={OrbitRadius:F0}, m1={sunMass:F0}, V0={v0:F4}\n";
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

    /// <summary>
    /// SpinUp_EarthV0_Click
    /// </summary>
    private void SpinUp_EarthV0_Click(object sender, RoutedEventArgs e)
    {
        ChangeNumericInput(ref earthV0Input, nameof(EarthV0Input), 0.1);
    }

    /// <summary>
    /// SpinDown_EarthV0_Click
    /// </summary>
    private void SpinDown_EarthV0_Click(object sender, RoutedEventArgs e)
    {
        ChangeNumericInput(ref earthV0Input, nameof(EarthV0Input), -0.1);
    }

    /// <summary>
    /// SpinUp_SunMass_Click
    /// </summary>
    private void SpinUp_SunMass_Click(object sender, RoutedEventArgs e)
    {
        ChangeNumericInput(ref sunMassInput, nameof(SunMassInput), 100);
    }

    /// <summary>
    /// SpinDown_SunMass_Click
    /// </summary>
    private void SpinDown_SunMass_Click(object sender, RoutedEventArgs e)
    {
        ChangeNumericInput(ref sunMassInput, nameof(SunMassInput), -100);
    }

    /// <summary>
    /// SpinUp_EarthMass_Click
    /// </summary>
    private void SpinUp_EarthMass_Click(object sender, RoutedEventArgs e)
    {
        ChangeNumericInput(ref earthMassInput, nameof(EarthMassInput), 0.1);
    }

    /// <summary>
    /// SpinDown_EarthMass_Click
    /// </summary>
    private void SpinDown_EarthMass_Click(object sender, RoutedEventArgs e)
    {
        ChangeNumericInput(ref earthMassInput, nameof(EarthMassInput), -0.1);
    }

    /// <summary>
    /// SpinUp_Gamma_Click
    /// </summary>
    private void SpinUp_Gamma_Click(object sender, RoutedEventArgs e)
    {
        ChangeNumericInput(ref gammaInput, nameof(GammaInput), 0.1);
    }

    /// <summary>
    /// SpinDown_Gamma_Click
    /// </summary>
    private void SpinDown_Gamma_Click(object sender, RoutedEventArgs e)
    {
        ChangeNumericInput(ref gammaInput, nameof(GammaInput), -0.1);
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

    /// <summary>
    /// Body_MouseLeftButtonDown
    /// Startet das Ziehen von Sonne oder Erde
    /// </summary>
    private void Body_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Ellipse body)
        {
            return;
        }

        if (isRunning)
        {
            isRunning = false;
            CompositionTarget.Rendering -= CompositionTarget_Rendering;
            Output += "--- Simulation gestoppt (Objekt wird verschoben) ---\n";
        }

        Point mousePos = e.GetPosition(SimulationCanvas);
        double bodyCenterX = body == Sun ? sunX : earthX;
        double bodyCenterY = body == Sun ? sunY : earthY;

        dragOffsetX = bodyCenterX - mousePos.X;
        dragOffsetY = bodyCenterY - mousePos.Y;

        draggedBody = body;
        isDragging = true;
        body.CaptureMouse();
        e.Handled = true;
    }

    /// <summary>
    /// Body_MouseMove
    /// Aktualisiert Position während des Ziehens
    /// </summary>
    private void Body_MouseMove(object sender, MouseEventArgs e)
    {
        if (!isDragging || draggedBody is null)
        {
            return;
        }

        Point mousePos = e.GetPosition(SimulationCanvas);
        double newX = mousePos.X + dragOffsetX;
        double newY = mousePos.Y + dragOffsetY;

        double halfWidth = draggedBody.Width / 2;
        double halfHeight = draggedBody.Height / 2;

        newX = Math.Clamp(newX, halfWidth, SimulationCanvas.ActualWidth - halfWidth);
        newY = Math.Clamp(newY, halfHeight, SimulationCanvas.ActualHeight - halfHeight);

        if (draggedBody == Sun)
        {
            sunX = newX;
            sunY = newY;
        }
        else if (draggedBody == Earth)
        {
            earthX = newX;
            earthY = newY;
        }

        UpdatePositions(addTrailDot: false);
    }

    /// <summary>
    /// Body_MouseLeftButtonUp
    /// Beendet das Ziehen
    /// </summary>
    private void Body_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!isDragging || draggedBody is null)
        {
            return;
        }

        draggedBody.ReleaseMouseCapture();

        string bodyName = draggedBody == Sun ? "Sonne" : "Erde";
        double x = draggedBody == Sun ? sunX : earthX;
        double y = draggedBody == Sun ? sunY : earthY;

        draggedBody = null;
        isDragging = false;

        Message = $"{bodyName} positioniert";
        Output += $"{bodyName} gesetzt auf X={x:F0}, Y={y:F0}\n";
        e.Handled = true;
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
    /// CompositionTarget_Rendering
    /// Wird synchron zum Bildschirm-Rendering (VSync) für jeden Frame aufgerufen.
    /// Dadurch läuft die Animation deutlich flüssiger als mit einem DispatcherTimer,
    /// der nur mit Background-Priorität tickt.
    /// </summary>
    private void CompositionTarget_Rendering(object? sender, EventArgs e)
    {
        double elapsedSeconds = animationStopwatch.Elapsed.TotalSeconds;
        animationStopwatch.Restart();

        // Sehr große Zeitsprünge (z.B. nach Fenster-Minimieren) begrenzen,
        // damit die Simulation nicht "springt".
        elapsedSeconds = Math.Min(elapsedSeconds, 0.1);

        double step = elapsedSeconds * TimeScale;

        var nextState = CalculateNewPosition(
            earthX,
            earthY,
            earthSpeedX,
            earthSpeedY,
            sunX,
            sunY,
            sunMass,
            earthMass,
            gamma,
            step);

        earthX = nextState.newX;
        earthY = nextState.newY;
        earthSpeedX = nextState.newSpeedX;
        earthSpeedY = nextState.newSpeedY;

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
        Output += $"m1={SunMassInput}, m2={EarthMassInput}, gamma={gamma:F2}\n";
        Output += $"Gama Eingabe: {GammaInput}\n";
        Output += $"Formel F: {ForceFormulaInput}\n";
        Output += $"V0 Eingabe: {EarthV0Input}\n";
        Output += $"Geschwindigkeit: vX={earthSpeedX:F1}, vY={earthSpeedY:F1}\n";
        Output += $"Zeitskalierung: {TimeScale:F1}\n";
    }

    /// <summary>
    /// TryParseNumber
    /// </summary>
    /// <param name="input"></param>
    /// <param name="value"></param>
    /// <returns></returns>
    private bool TryParseNumber(string input, out double value)
    {
        if (double.TryParse(input, NumberStyles.Float, CultureInfo.CurrentCulture, out value))
        {
            return true;
        }

        return double.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// TryParseGamma
    /// </summary>
    /// <param name="parsedGamma"></param>
    /// <returns></returns>
    private bool TryParseGamma(out double parsedGamma)
    {
        parsedGamma = 0;
        return TryParseNumber(GammaInput, out parsedGamma) && parsedGamma > 0;
    }

    /// <summary>
    /// TryParseV0
    /// </summary>
    /// <param name="v0"></param>
    /// <returns></returns>
    private bool TryParseV0(out double v0)
    {
        return TryParseNumber(EarthV0Input, out v0);
    }

    /// <summary>
    /// TryParseMasses
    /// </summary>
    /// <param name="parsedSunMass"></param>
    /// <param name="parsedEarthMass"></param>
    /// <returns></returns>
    private bool TryParseMasses(out double parsedSunMass, out double parsedEarthMass)
    {
        parsedSunMass = 0;
        parsedEarthMass = 0;

        if (!TryParseNumber(SunMassInput, out parsedSunMass) || parsedSunMass <= 0)
        {
            return false;
        }

        if (!TryParseNumber(EarthMassInput, out parsedEarthMass) || parsedEarthMass <= 0)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// ChangeNumericInput
    /// Erhöht/verringert den aktuellen Wert eines Eingabefelds um ein Delta
    /// und setzt die zugehörige Property, damit das Binding aktualisiert wird.
    /// </summary>
    /// <param name="currentField">Backing-Field der Property</param>
    /// <param name="propertyName">Name der Property für den Setter-Aufruf</param>
    /// <param name="delta">Schrittweite (positiv = erhöhen, negativ = verringern)</param>
    private void ChangeNumericInput(ref string currentField, string propertyName, double delta)
    {
        if (!TryParseNumber(currentField, out double value))
        {
            value = 0;
        }

        value += delta;

        if (propertyName is nameof(SunMassInput) or nameof(EarthMassInput))
        {
            value = Math.Max(value, 0.1);
        }

        if (propertyName == nameof(GammaInput))
        {
            value = Math.Max(value, 0.1);
        }

        string newValue = value.ToString("0.##", CultureInfo.CurrentCulture);

        switch (propertyName)
        {
            case nameof(EarthV0Input):
                EarthV0Input = newValue;
                break;
            case nameof(SunMassInput):
                SunMassInput = newValue;
                break;
            case nameof(EarthMassInput):
                EarthMassInput = newValue;
                break;
            case nameof(GammaInput):
                GammaInput = newValue;
                break;
        }
    }

    /// <summary>
    /// 
    /// </summary>
    /// <param name="v0"></param>
    /// <returns></returns>
    private bool ApplyTangentialVelocity(double v0)
    {
        double dx = earthX - sunX;
        double dy = earthY - sunY;
        double radius = Math.Sqrt(dx * dx + dy * dy);

        if (radius < 0.001)
        {
            return false;
        }

        double tx = -dy / radius;
        double ty = dx / radius;

        earthSpeedX = tx * v0;
        earthSpeedY = ty * v0;
        return true;
    }

    /// <summary>
    /// TryInitializeForceExpression
    /// Initialisiert die NCalc-Expression aus dem Formelfeld.
    /// </summary>
    private bool TryInitializeForceExpression()
    {
        try
        {
            string formula = NormalizeFormula(ForceFormulaInput);
            forceExpression = new NCalc.Expression(formula);
            formulaErrorShown = false;
            return true;
        }
        catch (Exception ex)
        {
            ReportFormulaErrorInMessage($"Parserfehler in Formel F: {NormalizeErrorText(ex.Message)}");
            forceExpression = null;
            return false;
        }
    }

    /// <summary>
    /// TryEvaluateForce
    /// Berechnet F aus der vorbereiteten NCalc-Expression.
    /// Unterstützte Variablen: Gama/gamma/G, m1, m2, r
    /// </summary>
    private bool TryEvaluateForce(double m1, double m2, double r, out double force)
    {
        force = 0;

        if (r <= 0 || forceExpression is null)
        {
            return false;
        }

        try
        {
            forceExpression.Parameters["m1"] = m1;
            forceExpression.Parameters["m2"] = m2;
            forceExpression.Parameters["r"] = r;
            forceExpression.Parameters["Gama"] = gamma;
            forceExpression.Parameters["Gamma"] = gamma;
            forceExpression.Parameters["gamma"] = gamma;
            forceExpression.Parameters["G"] = gamma;

            object? result = forceExpression.Evaluate();
            double parsed = Convert.ToDouble(result, CultureInfo.InvariantCulture);

            if (double.IsNaN(parsed) || double.IsInfinity(parsed))
            {
                ReportFormulaErrorInMessage("Formel F liefert keinen gültigen Zahlenwert");
                return false;
            }

            force = parsed;
            return true;
        }
        catch (Exception ex)
        {
            ReportFormulaErrorInMessage($"Parserfehler beim Auswerten von Formel F: {NormalizeErrorText(ex.Message)}");
            return false;
        }
    }

    /// <summary>
    /// NormalizeErrorText
    /// Macht Fehltexte einzeilig für die Anzeige im Message-Label.
    /// </summary>
    /// <param name="text"></param>
    /// <returns></returns>
    private static string NormalizeErrorText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "Unbekannter Fehler";
        }

        return text
            .Replace("\r", " ")
            .Replace("\n", " ")
            .Trim();
    }

    /// <summary>
    /// ReportFormulaErrorInMessage
    /// Zeigt Parser-/Formelfehler einmalig im Message-Bereich an.
    /// </summary>
    /// <param name="text"></param>
    private void ReportFormulaErrorInMessage(string text)
    {
        if (formulaErrorShown)
        {
            return;
        }

        formulaErrorShown = true;
        Message = text;
    }

    /// <summary>
    /// NormalizeFormula
    /// Wandelt '^2' in eine Multiplikation um, damit Formeln wie r^2 funktionieren.
    /// </summary>
    private static string NormalizeFormula(string formula)
    {
        if (string.IsNullOrWhiteSpace(formula))
        {
            return "0";
        }

        return Regex.Replace(
            formula,
            @"(?<term>\w+|\([^()]+\))\s*\^\s*2",
            "(${term}*${term})");
    }

    /// <summary>
    /// UpdatePositions
    /// Aktualisiert die visuellen Positionen im Canvas
    /// </summary>
    private void UpdatePositions(bool addTrailDot = true)
    {
        // Sonne positionieren (Mittelpunkt des Kreises)
        Canvas.SetLeft(Sun, sunX - Sun.Width / 2);
        Canvas.SetTop(Sun, sunY - Sun.Height / 2);

        // Erde positionieren (Mittelpunkt des Kreises)
        Canvas.SetLeft(Earth, earthX - Earth.Width / 2);
        Canvas.SetTop(Earth, earthY - Earth.Height / 2);

        // Bahnpunkt setzen (kleiner Dot an der aktuellen Position)
        if (addTrailDot)
        {
            AddTrailDot(earthX, earthY);
        }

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
        trailDots.Enqueue(dot);

        // Älteste Punkte entfernen, wenn die maximale Anzahl überschritten wird
        while (trailDots.Count > MaxTrailDots)
        {
            SimulationCanvas.Children.Remove(trailDots.Dequeue());
        }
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

        trailDots.Clear();
    }

    /// <summary>
    /// CalculateNewPosition
    /// Berechnet einen Euler-Schritt mit Newtons Gravitationsgesetz
    /// F = gamma * (m1 * m2) / (r*r)
    /// </summary>
    private (double newX, double newY, double newSpeedX, double newSpeedY) CalculateNewPosition(
        double x,
        double y,
        double speedX,
        double speedY,
        double centerX,
        double centerY,
        double m1,
        double m2,
        double gammaValue,
        double time)
    {
        double dx = centerX - x;
        double dy = centerY - y;
        double rSquared = dx * dx + dy * dy;

        if (rSquared < 0.0001)
        {
            return (x, y, speedX, speedY);
        }

        double r = Math.Sqrt(rSquared);
        if (!TryEvaluateForce(m1, m2, r, out double force))
        {
            return (x, y, speedX, speedY);
        }

        double acceleration = force / m2;

        double ax = acceleration * (dx / r);
        double ay = acceleration * (dy / r);

        double newSpeedX = speedX + ax * time;
        double newSpeedY = speedY + ay * time;

        double newX = x + newSpeedX * time;
        double newY = y + newSpeedY * time;

        return (newX, newY, newSpeedX, newSpeedY);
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