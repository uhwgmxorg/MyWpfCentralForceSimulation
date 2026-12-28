using NCalc;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Globalization;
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

    private string Version = "1.0.0.0";

    private const string DefaultEarthV0Input = "2.24";
    private const string DefaultSunMassInput = "5000";
    private const string DefaultEarthMassInput = "1";
    private const string DefaultGammaInput = "1";
    private const string DefaultForceFormulaInput = "Gama*((m1*m2)/(r^2))";
    private const string DefaultTimeScaleInput = "20";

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

    private string diagnostics = string.Empty;
    public string Diagnostics
    {
        get { return diagnostics; }
        set { SetField(ref diagnostics, value, nameof(Diagnostics)); }
    }

    private string earthV0Input = DefaultEarthV0Input;
    public string EarthV0Input
    {
        get { return earthV0Input; }
        set
        {
            if (SetField(ref earthV0Input, value, nameof(EarthV0Input)))
            {
                applyV0OnStart = true;
            }
        }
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
        set
        {
            // The list commands are not formulas
            if (IsListCommand(value))
            {
                return;
            }

            SetField(ref forceFormulaInput, value, nameof(ForceFormulaInput));
        }
    }

    private string timeScaleInput = DefaultTimeScaleInput;
    public string TimeScaleInput
    {
        get { return timeScaleInput; }
        set { SetField(ref timeScaleInput, value, nameof(TimeScaleInput)); }
    }

    private ObservableCollection<string> itemList = new();
    public ObservableCollection<string> ItemList
    {
        get { return itemList; }
        set { SetField(ref this.itemList, value, nameof(ItemList)); }
    }

    private string selectedItem = string.Empty;
    public string SelectedItem
    {
        get
        {
            return selectedItem;
        }
        set
        {
            // null: the ComboBox lost its selection (text edited, list rebuilt) - keep the last value
            if (value is null)
            {
                return;
            }

            if (selectedItem != value)
            {
                selectedItem = value;
                OnPropertyChanged(nameof(SelectedItem));
            }

            if (value == ItemListToXml.DELETE_COMMAND)
            {
                // Change the list after the ComboBox has finished its selection change
                Dispatcher.BeginInvoke(new Action(DeleteAllItems), DispatcherPriority.Background);
            }
            else if (value == ItemListToXml.RESTORE_COMMAND)
            {
                Dispatcher.BeginInvoke(new Action(RestoreDefaultItems), DispatcherPriority.Background);
            }
            else
            {
                // Selecting a formula makes it the active one
                ForceFormulaInput = value;
            }
        }
    }
    #endregion

    public ItemListToXml ItemListToXml { get; set; }

    #region Simulation Variables
    // Sun position
    private double sunX = 200;
    private double sunY = 200;

    // Earth position
    private double earthX = 100;
    private double earthY = 100;

    // Velocity components
    private double earthSpeedX = 2;
    private double earthSpeedY = 1;

    // Physical parameters
    private double gamma = 1.0;
    private double sunMass = 5000;
    private double earthMass = 1;
    private NCalc.Expression? forceExpression;

    // Variables allowed in formula F
    private static readonly HashSet<string> KnownParams = new(StringComparer.OrdinalIgnoreCase) { "m1", "m2", "r", "Gama", "Gamma", "G" };

    // Fixed Earth-Sun distance for automatic circular-orbit setup
    private const double OrbitRadius = 150;

    // Simulation time that passes per real second (user setting).
    private double timeScale = 20.0;

    // Integration: velocity Verlet with an adaptive step. The step depends only on
    // the physical state (never on the frame rate), so a run is reproducible.
    // FixedTimeStep is the upper limit; near the Sun (steep forces, e.g. 1/r^3)
    // the step shrinks to AdaptiveEta * min(sqrt(r/a), r/v).
    private const double FixedTimeStep = 0.05;
    private const double MinTimeStep = 0.0001;
    private const double AdaptiveEta = 0.02;
    private const int MaxStepsPerFrame = 1000; // safety limit against a spiral of death

    // Simulation clock: each frame targetTime grows by elapsed seconds * timeScale,
    // simTime is advanced step by step until it reaches targetTime.
    private double simTime;
    private double targetTime;
    private double lastTimeStep = FixedTimeStep;
    private int lastStepsPerFrame;

    // Rendering-synchronized animation (instead of DispatcherTimer) for smoother motion
    private readonly Stopwatch animationStopwatch = new();
    private bool isRunning = false;

    // Frame counter for output (do not log on every frame)
    private int frameCounter = 0;
    private const int OutputEveryNFrames = 20; // Log only every 20 frames

    // Trail limit to avoid performance degradation during long runs
    private const int MaxTrailPoints = 5000;

    // Body radii in world units. Contact distance Sun-Earth = SunRadius + EarthRadius.
    private const double SunRadius = 20;
    private const double EarthRadius = 10;

    // View (zoom/pan): screen = world * viewScale + viewOffset
    private double viewScale = 1.0;
    private double viewOffsetX;
    private double viewOffsetY;
    private const double MinViewScale = 0.02;
    private const double MaxViewScale = 50;
    private bool isPanning;
    private Point panStart;
    private double panStartOffsetX;
    private double panStartOffsetY;

    // Diagnostics (per unit of m2): angular momentum and energy with their drift since Start
    private const int DiagnosticsEveryNFrames = 6;
    private int diagnosticsCounter;
    private double referenceEnergy = double.NaN;
    private double referenceAngularMomentum = double.NaN;

    // Default formula list (first start, "Restore Defaults")
    private static readonly string[] ExampleFormulas =
    {
        "Gama*((m1*m2)/(r^2))",                // Newton: closed ellipses
        "Gama*m1*m2/r^2.2",                    // slightly steeper: rosette orbit (not closed)
        "Gama*m1*m2*(1/r^2 + 20/r^3)",         // small 1/r^3 term: weak perihel precession
        "Gama*m1*m2*(1/r^2 + 50/r^3)",         // stronger perihel precession
        "Gama*m1*m2*(1/r^2 - 50/r^3)",         // repulsive core: Earth never reaches the Sun
        "Gama*m2*r*0.001",                     // Hooke spring force: closed ellipses
        "Gama*m1*m2/r^2*(1+0.3*Sin(r/10))",    // radial ripples
        "Gama*m1*m2/r^2*Exp(-r/200)",          // screened (Yukawa) force
        "Gama*m1*m2/r^3"                       // unstable: spiral into the Sun
    };

    // Drag and drop for initial conditions
    private bool isDragging;
    private Ellipse? draggedBody;
    private double dragOffsetX;
    private double dragOffsetY;

    // Prevent message spam on repeated formula-evaluation errors
    private bool formulaErrorShown;

    // True: the next Start sets the tangential velocity from V0 (fresh start).
    // False: Start resumes with the current velocity (e.g. after Stop).
    private bool applyV0OnStart = true;
    #endregion

    // The help window (null while it is closed)
    private HelpWindow? helpWindow;

    // Reference to the output TextBox for direct access
    private TextBox? outputTextBox;

    /// <summary>
    /// Constructor
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;

        Version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? Version;
        Title += $" - Version {Version}";
#if DEBUG
        Title += " - DEBUG";
#elif RELEASE
        Title += " - RELEASE";
#endif

        ItemListToXml = new ItemListToXml();
        bool listFileExisted = File.Exists(ItemListToXml.FileName);
        ItemList = ItemListToXml.Load(ref selectedItem);
        InitializeItemList(seedDefaults: !listFileExisted);

        // The formula that was active when the program was closed is active again
        string startFormula = string.IsNullOrWhiteSpace(selectedItem) || IsListCommand(selectedItem)
            ? DefaultForceFormulaInput
            : selectedItem;
        ForceFormulaInput = startFormula;
        SelectedItem = startFormula;

        // Let bindings use the current culture (e.g. comma as decimal separator)
        // instead of always en-US.
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag);

        // Save TextBox reference after loading
        Loaded += (s, e) => FindOutputTextBox();
    }

    /******************************/
    /*       Button Events        */
    /******************************/
    #region Button Events

    /// <summary>
    /// Button_Help_Click
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Button_Help_Click(object sender, RoutedEventArgs e)
    {
        ShowHelp();
    }

    /// <summary>
    /// ShowHelp
    /// Opens the help window (not modal, so it can stay open next to the simulation).
    /// Only one instance: a second call brings the open window to the front.
    /// </summary>
    private void ShowHelp()
    {
        if (helpWindow is null)
        {
            helpWindow = new HelpWindow { Owner = this };
            helpWindow.Closed += (s, e) => helpWindow = null;
            helpWindow.Show();
        }
        else
        {
            if (helpWindow.WindowState == WindowState.Minimized)
            {
                helpWindow.WindowState = WindowState.Normal;
            }

            helpWindow.Activate();
        }

        Message = "Help opened (F1)";
    }

    /// <summary>
    /// Window_PreviewKeyDown
    /// F1 opens the help.
    /// </summary>
    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.F1)
        {
            ShowHelp();
            e.Handled = true;
        }
    }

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
                Message = "Invalid mass";
                Output += "Please enter m1 and m2 as positive numbers.\n";
                return;
            }

            if (!TryParseGamma(out double parsedGamma))
            {
                Message = "Invalid gamma";
                Output += "Please enter gamma as a positive number.\n";
                return;
            }

            if (!TryParseTimeScale(out double parsedTimeScale))
            {
                Message = "Invalid time scale";
                Output += "Please enter the time scale as a positive number.\n";
                return;
            }

            sunMass = parsedSunMass;
            earthMass = parsedEarthMass;
            gamma = parsedGamma;
            timeScale = parsedTimeScale;

            if (!TryInitializeForceExpression())
            {
                Message = "Invalid formula";
                Output += "Formula F could not be initialized. Example: Gama*((m1*m2)/(r^2))\n";
                return;
            }

            bool freshStart = applyV0OnStart;
            if (freshStart)
            {
                if (!TryParseV0(out double v0))
                {
                    Message = "Invalid V0 value";
                    Output += "Please enter V0 as a number (e.g. 2.24 or 2,24).\n";
                    return;
                }

                if (!ApplyTangentialVelocity(v0))
                {
                    Message = "Could not set V0";
                    Output += "Earth and Sun are too close for a tangential direction.\n";
                    return;
                }

                applyV0OnStart = false;
            }

            isRunning = true;
            simTime = 0;
            targetTime = 0;
            ResetDiagnosticReference();
            animationStopwatch.Restart();
            CompositionTarget.Rendering += CompositionTarget_Rendering;
            Message = "Simulation started";
            Output += "--- Simulation started ---\n";
            Output += $"m1={sunMass:F3}, m2={earthMass:F3}, gamma={gamma:F2}\n";
            Output += $"Formula F: {ForceFormulaInput}\n";
            Output += freshStart
                ? $"V0 set: {EarthV0Input} | vX={earthSpeedX:F2}, vY={earthSpeedY:F2}\n"
                : $"Resumed | vX={earthSpeedX:F2}, vY={earthSpeedY:F2}\n";
            Output += $"Time scale: {timeScale:F1}\n";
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
            Message = "Simulation stopped";
            Output += "--- Simulation stopped ---\n";
        }
    }

    /// <summary>
    /// Button_ClearDots_Click
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Button_ClearDots_Click(object sender, RoutedEventArgs e)
    {
        ClearTrail();
        Message = "Trail cleared";
        Output += "--- Trail cleared ---\n";
    }

    /// <summary>
    /// Button_CenterEarth_Click
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Button_CenterEarth_Click(object sender, RoutedEventArgs e)
    {
        // Center of the visible canvas area (keeps zoom/pan)
        Point center = CanvasCenterWorld();
        earthX = center.X;
        earthY = center.Y;

        ClearTrail(); // teleport: the old trail would be connected by a straight line
        UpdatePositions(addTrailDot: false);

        Message = "Earth centered";
        Output += "--- Earth moved to canvas center ---\n";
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

        Message = "Reset positions";

        // Back to the default view (no zoom/pan) and a fresh simulation clock
        ResetView();
        ResetSimulationClock();

        // Sun position
        // Place the Sun in the center of the canvas
        sunX = SimulationCanvas.ActualWidth / 2;
        sunY = SimulationCanvas.ActualHeight / 2;

        // Earth position
        earthX = 100;
        earthY = 100;

        // Reset default input values
        EarthV0Input = DefaultEarthV0Input;
        SunMassInput = DefaultSunMassInput;
        EarthMassInput = DefaultEarthMassInput;
        GammaInput = DefaultGammaInput;
        ForceFormulaInput = DefaultForceFormulaInput;
        TimeScaleInput = DefaultTimeScaleInput;

        // Make sure the default formula is part of the ComboBox list
        if (!ItemList.Contains(DefaultForceFormulaInput))
        {
            ItemList.Insert(0, DefaultForceFormulaInput);
        }
        SelectedItem = DefaultForceFormulaInput;

        // Reset internal simulation values
        TryParseMasses(out sunMass, out earthMass);
        TryParseGamma(out gamma);
        TryParseTimeScale(out timeScale);
        TryInitializeForceExpression();
        if (TryParseV0(out double resetV0) && ApplyTangentialVelocity(resetV0))
        {
            applyV0OnStart = false;
        }

        // Clear trail dots
        ClearTrail();

        UpdatePositions();

        Output += "--- Reset ---\n";
        Output += $"Sun: X={sunX:F0}, Y={sunY:F0}\n";
        Output += $"Earth: X={earthX:F0}, Y={earthY:F0}\n";
    }

    /// <summary>
    /// Button_CircularOrbit_Click
    /// Sets Earth position and V0 so an exact circular orbit is created:
    /// v0 = sqrt(r * F(r) / m2)  (for F = gamma*m1*m2/r^2: sqrt(gamma*m1/r))
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Button_CircularOrbit_Click(object sender, RoutedEventArgs e)
    {
        if (!TryParseMasses(out double parsedSunMass, out double parsedEarthMass))
        {
            Message = "Invalid mass";
            Output += "Please enter m1 and m2 as positive numbers.\n";
            return;
        }

        if (!TryParseGamma(out double parsedGamma))
        {
            Message = "Invalid gamma";
            Output += "Please enter gamma as a positive number.\n";
            return;
        }

        if (!TryParseTimeScale(out double parsedTimeScale))
        {
            Message = "Invalid time scale";
            Output += "Please enter the time scale as a positive number.\n";
            return;
        }

        isRunning = false;
        CompositionTarget.Rendering -= CompositionTarget_Rendering;

        sunMass = parsedSunMass;
        earthMass = parsedEarthMass;
        gamma = parsedGamma;
        timeScale = parsedTimeScale;

        if (!TryInitializeForceExpression())
        {
            Message = "Invalid formula";
            Output += "Formula F could not be initialized. Example: Gama*((m1*m2)/(r^2))\n";
            return;
        }

        // Place the Sun at the center of the visible canvas area (keeps zoom/pan)
        Point center = CanvasCenterWorld();
        sunX = center.X;
        sunY = center.Y;
        ResetSimulationClock();

        // Place Earth at a fixed radius to the right of the Sun
        earthX = sunX + OrbitRadius;
        earthY = sunY;

        // Circular orbit: centripetal condition m2 * v^2 / r = F(r)
        // => v0 = sqrt(r * F(r) / m2). Works for any attractive force law F.
        if (!TryEvaluateForce(sunMass, earthMass, OrbitRadius, out double force) || force <= 0)
        {
            Message = "No circular orbit possible";
            Output += "Formula F must return a positive (attractive) force at the orbit radius.\n";
            return;
        }

        double v0 = Math.Sqrt(OrbitRadius * force / earthMass);
        EarthV0Input = v0.ToString("0.####", CultureInfo.CurrentCulture);

        ApplyTangentialVelocity(v0);
        applyV0OnStart = false; // exact (unrounded) velocity stays in use on Start

        ClearTrail();
        UpdatePositions();

        Message = "Circular orbit set";
        Output += "--- Circular orbit ---\n";
        Output += $"r={OrbitRadius:F0}, m1={sunMass:F0}, V0={v0:F4}\n";
        Output += $"Earth: X={earthX:F0}, Y={earthY:F0}\n";
    }

    /// <summary>
    /// Button_ParseFormula_Click
    /// Checks whether the formula in ForceFormulaInput is syntactically valid (parseable)
    /// and reports the result in Message.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Button_ParseFormula_Click(object sender, RoutedEventArgs e)
    {
        formulaErrorShown = false;

        if (!TryInitializeForceExpression())
        {
            return;
        }

        Message = $"Formula f(r)={ForceFormulaInput} is syntactically valid";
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

    /// <summary>
    /// SpinUp_TimeScale_Click
    /// </summary>
    private void SpinUp_TimeScale_Click(object sender, RoutedEventArgs e)
    {
        ChangeNumericInput(ref timeScaleInput, nameof(TimeScaleInput), 1);
    }

    /// <summary>
    /// SpinDown_TimeScale_Click
    /// </summary>
    private void SpinDown_TimeScale_Click(object sender, RoutedEventArgs e)
    {
        ChangeNumericInput(ref timeScaleInput, nameof(TimeScaleInput), -1);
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

        // Prepare formula F (needed for the energy display); errors are shown in Message
        TryInitializeForceExpression();

        // Set initial positions
        InitializePositions();
    }

    /// <summary>
    /// ComboBox_KeyDown
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void ComboBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Return && sender is ComboBox comboBox)
        {
            AddItemToList(comboBox.Text);
        }
    }

    /// <summary>
    /// ComboBox_PreviewKeyDown
    /// Delete with an open list removes the selected formula from the list.
    /// (Preview event: the editable ComboBox handles Delete itself in its text box first.)
    /// </summary>
    private void ComboBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Delete
            && sender is ComboBox comboBox
            && comboBox.IsDropDownOpen
            && comboBox.SelectedItem is string item
            && !IsListCommand(item))
        {
            ItemList.Remove(item);
            Message = "Formula removed from the list";

            // The ComboBox may clear its text with the selection: show the active formula again
            Dispatcher.BeginInvoke(new Action(() => OnPropertyChanged(nameof(ForceFormulaInput))), DispatcherPriority.Background);
            e.Handled = true;
        }
    }

    /// <summary>
    /// ComboBox_LostFocus
    /// Adds the ComboBox text to the list when the ComboBox loses focus.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void ComboBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not ComboBox comboBox || comboBox.IsKeyboardFocusWithin)
        {
            return;
        }

        AddItemToList(comboBox.Text);
    }

    /// <summary>
    /// AddItemToList
    /// Inserts a new entry at the top of the list if it is not empty,
    /// not the delete command and not already present.
    /// </summary>
    /// <param name="newItemValue"></param>
    private void AddItemToList(string? newItemValue)
    {
        if (string.IsNullOrWhiteSpace(newItemValue) || IsListCommand(newItemValue))
        {
            return;
        }

        string key = FormulaKey(newItemValue);
        if (!ItemList.Any(item => FormulaKey(item) == key))
        {
            ItemList.Insert(0, newItemValue);
        }
    }

    /// <summary>
    /// Lable_Message_MouseDown
    /// Clear message
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Lable_Message_MouseDown(object sender, MouseButtonEventArgs e)
    {
        Message = "";
    }

    /// <summary>
    /// Body_MouseLeftButtonDown
    /// Starts dragging Sun or Earth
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
            Output += "--- Simulation stopped (object is being moved) ---\n";
        }

        // Moving a body changes the initial condition: the old trail would be misleading
        ClearTrail();

        Point mouseWorld = ScreenToWorld(e.GetPosition(SimulationCanvas));
        double bodyCenterX = body == Sun ? sunX : earthX;
        double bodyCenterY = body == Sun ? sunY : earthY;

        dragOffsetX = bodyCenterX - mouseWorld.X;
        dragOffsetY = bodyCenterY - mouseWorld.Y;

        draggedBody = body;
        isDragging = true;
        applyV0OnStart = true; // position changes -> tangential V0 must be recomputed
        body.CaptureMouse();
        e.Handled = true;
    }

    /// <summary>
    /// Body_MouseMove
    /// Updates position while dragging
    /// </summary>
    private void Body_MouseMove(object sender, MouseEventArgs e)
    {
        if (!isDragging || draggedBody is null)
        {
            return;
        }

        Point mouseWorld = ScreenToWorld(e.GetPosition(SimulationCanvas));
        Point screen = WorldToScreen(mouseWorld.X + dragOffsetX, mouseWorld.Y + dragOffsetY);

        // Keep the body inside the visible canvas
        double halfWidth = draggedBody.Width / 2;
        double halfHeight = draggedBody.Height / 2;
        double screenX = Math.Clamp(screen.X, halfWidth, Math.Max(halfWidth, SimulationCanvas.ActualWidth - halfWidth));
        double screenY = Math.Clamp(screen.Y, halfHeight, Math.Max(halfHeight, SimulationCanvas.ActualHeight - halfHeight));

        Point world = ScreenToWorld(new Point(screenX, screenY));

        if (draggedBody == Sun)
        {
            sunX = world.X;
            sunY = world.Y;
        }
        else if (draggedBody == Earth)
        {
            earthX = world.X;
            earthY = world.Y;
        }

        UpdatePositions(addTrailDot: false);
    }

    /// <summary>
    /// Body_MouseLeftButtonUp
    /// Ends dragging
    /// </summary>
    private void Body_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!isDragging || draggedBody is null)
        {
            return;
        }

        draggedBody.ReleaseMouseCapture();

        string bodyName = draggedBody == Sun ? "Sun" : "Earth";
        double x = draggedBody == Sun ? sunX : earthX;
        double y = draggedBody == Sun ? sunY : earthY;

        draggedBody = null;
        isDragging = false;

        Message = $"{bodyName} positioned";
        Output += $"{bodyName} set to X={x:F0}, Y={y:F0}\n";
        e.Handled = true;
    }

    /// <summary>
    /// SimulationCanvas_MouseWheel
    /// Zooms around the mouse cursor.
    /// </summary>
    private void SimulationCanvas_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        Point cursor = e.GetPosition(SimulationCanvas);
        Point world = ScreenToWorld(cursor);

        double factor = e.Delta > 0 ? 1.15 : 1 / 1.15;
        viewScale = Math.Clamp(viewScale * factor, MinViewScale, MaxViewScale);

        // Keep the world point under the cursor fixed
        viewOffsetX = cursor.X - world.X * viewScale;
        viewOffsetY = cursor.Y - world.Y * viewScale;

        RefreshView();
        e.Handled = true;
    }

    /// <summary>
    /// SimulationCanvas_MouseLeftButtonDown
    /// Background click: starts panning, double-click fits the view to the orbit.
    /// (Sun and Earth handle and swallow their own clicks.)
    /// </summary>
    private void SimulationCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            FitView();
            e.Handled = true;
            return;
        }

        isPanning = true;
        panStart = e.GetPosition(SimulationCanvas);
        panStartOffsetX = viewOffsetX;
        panStartOffsetY = viewOffsetY;
        SimulationCanvas.CaptureMouse();
        e.Handled = true;
    }

    /// <summary>
    /// SimulationCanvas_MouseMove
    /// </summary>
    private void SimulationCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!isPanning)
        {
            return;
        }

        Point current = e.GetPosition(SimulationCanvas);
        viewOffsetX = panStartOffsetX + (current.X - panStart.X);
        viewOffsetY = panStartOffsetY + (current.Y - panStart.Y);
        RefreshView();
    }

    /// <summary>
    /// SimulationCanvas_MouseLeftButtonUp
    /// </summary>
    private void SimulationCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!isPanning)
        {
            return;
        }

        isPanning = false;
        SimulationCanvas.ReleaseMouseCapture();
        e.Handled = true;
    }

    /// <summary>
    /// OnClosed
    /// Replaces the finalizer: finalizers are not run on process exit in .NET 5+,
    /// so saving and cleanup must happen here.
    /// </summary>
    protected override void OnClosed(EventArgs e)
    {
        CompositionTarget.Rendering -= CompositionTarget_Rendering;
        animationStopwatch.Stop();

        // Save the list and the formula that is active now (also if the ComboBox still has the focus).
        // The active formula is not added to the list here: otherwise a deleted entry would come back.
        string activeFormula = FormulaComboBox.Text;
        if (string.IsNullOrWhiteSpace(activeFormula) || IsListCommand(activeFormula))
        {
            activeFormula = ForceFormulaInput;
        }

        ItemListToXml.Save(activeFormula, ItemList);
        base.OnClosed(e);
    }

    #endregion
    /******************************/
    /*      Other Functions       */
    /******************************/
    #region Other Functions

    /// <summary>
    /// FindOutputTextBox
    /// Finds the output TextBox in the visual tree
    /// </summary>
    private void FindOutputTextBox()
    {
        // Search all TextBoxes in the grid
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
    /// Called once per frame in sync with screen rendering (VSync).
    /// This makes animation smoother than using DispatcherTimer
    /// that only ticks with Background priority.
    /// </summary>
    private void CompositionTarget_Rendering(object? sender, EventArgs e)
    {
        double elapsedSeconds = animationStopwatch.Elapsed.TotalSeconds;
        animationStopwatch.Restart();

        // Limit very large time jumps (e.g. after window minimize)
        // so the simulation does not "jump".
        elapsedSeconds = Math.Min(elapsedSeconds, 0.1);

        targetTime += elapsedSeconds * timeScale;

        int steps = 0;
        while (simTime < targetTime && steps < MaxStepsPerFrame)
        {
            StepResult result = AdvanceOneStep(out double dt);

            if (result == StepResult.Collision)
            {
                StopSimulation("Earth hit the Sun", "--- Collision with the Sun: simulation stopped ---\n");
                break;
            }

            if (result == StepResult.Failed)
            {
                // Force/acceleration not computable (e.g. invalid formula result)
                targetTime = simTime;
                break;
            }

            simTime += dt;
            lastTimeStep = dt;
            steps++;
        }

        if (steps >= MaxStepsPerFrame)
        {
            targetTime = simTime; // discard what cannot be caught up
        }

        lastStepsPerFrame = steps;

        UpdatePositions();
    }

    /// <summary>
    /// ScrollOutputToEnd
    /// Automatically scrolls the TextBox to the bottom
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
    /// Sets initial positions of Sun and Earth
    /// </summary>
    private void InitializePositions()
    {
        // Sun in the center
        sunX = SimulationCanvas.ActualWidth / 2;
        sunY = SimulationCanvas.ActualHeight / 2;

        // Earth in the top-left area
        earthX = 100;
        earthY = 100;

        // Initial velocity from V0 (same as Reset), so the display is consistent
        if (TryParseV0(out double initialV0) && ApplyTangentialVelocity(initialV0))
        {
            applyV0OnStart = false;
        }

        UpdatePositions();

        Output = "Initial positions set:\n";
        Output += $"Sun: X={sunX:F0}, Y={sunY:F0}\n";
        Output += $"Earth: X={earthX:F0}, Y={earthY:F0}\n";
        Output += $"m1={SunMassInput}, m2={EarthMassInput}, gamma={gamma:F2}\n";
        Output += $"Gamma input: {GammaInput}\n";
        Output += $"Formula F: {ForceFormulaInput}\n";
        Output += $"V0 input: {EarthV0Input}\n";
        Output += $"Geschwindigkeit: vX={earthSpeedX:F1}, vY={earthSpeedY:F1}\n";
        Output += $"Time scale: {timeScale:F1}\n";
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
    /// TryParseTimeScale
    /// </summary>
    /// <param name="parsedTimeScale"></param>
    /// <returns></returns>
    private bool TryParseTimeScale(out double parsedTimeScale)
    {
        parsedTimeScale = 0;
        return TryParseNumber(TimeScaleInput, out parsedTimeScale) && parsedTimeScale > 0;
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
    /// Increases/decreases current value of an input field by delta
    /// and sets the related property so binding updates.
    /// </summary>
    /// <param name="currentField">Backing field of the property</param>
    /// <param name="propertyName">Property name for setter dispatch</param>
    /// <param name="delta">Step size (positive = increase, negative = decrease)</param>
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

        if (propertyName == nameof(TimeScaleInput))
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
            case nameof(TimeScaleInput):
                TimeScaleInput = newValue;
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
    /// Initializes the NCalc expression from the formula field.
    /// </summary>
    private bool TryInitializeForceExpression()
    {
        try
        {
            var expression = CreateExpression();

            if (expression.HasErrors())
            {
                ReportFormulaErrorInMessage($"Parse error in formula F: {NormalizeErrorText(expression.Error?.Message ?? string.Empty)}");
                forceExpression = null;
                return false;
            }

            var unknown = expression.GetParameterNames()
                .Where(n => !KnownParams.Contains(n))
                .ToList();

            if (unknown.Count > 0)
            {
                ReportFormulaErrorInMessage($"Unknown variable(s) in formula F: {string.Join(", ", unknown)}");
                forceExpression = null;
                return false;
            }

            forceExpression = expression;
            formulaErrorShown = false;
            return true;
        }
        catch (Exception ex)
        {
            ReportFormulaErrorInMessage($"Parse error in formula F: {NormalizeErrorText(ex.Message)}");
            forceExpression = null;
            return false;
        }
    }

    /// <summary>
    /// CreateExpression
    /// Builds the NCalc expression from ForceFormulaInput.
    /// '^' is replaced by the NCalc power operator '**'.
    /// </summary>
    private NCalc.Expression CreateExpression()
    {
        string formula = NormalizeFormula(ForceFormulaInput);
        return new NCalc.Expression(formula, ExpressionOptions.IgnoreCaseAtBuiltInFunctions);
    }

    /// <summary>
    /// SetForceParameters
    /// Sets all variables of formula F in one place (lower and upper case variants).
    /// </summary>
    private void SetForceParameters(NCalc.Expression expression, double m1, double m2, double r)
    {
        expression.Parameters["m1"] = m1;
        expression.Parameters["m2"] = m2;
        expression.Parameters["r"] = r;
        expression.Parameters["M1"] = m1;
        expression.Parameters["M2"] = m2;
        expression.Parameters["R"] = r;
        expression.Parameters["Gama"] = gamma;
        expression.Parameters["Gamma"] = gamma;
        expression.Parameters["gamma"] = gamma;
        expression.Parameters["G"] = gamma;
    }

    /// <summary>
    /// TryEvaluateForce
    /// Evaluates F from the prepared NCalc expression.
    /// Supported variables: Gama/gamma/G, m1, m2, r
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
            SetForceParameters(forceExpression, m1, m2, r);

            object? result = forceExpression.Evaluate();
            double parsed = Convert.ToDouble(result, CultureInfo.InvariantCulture);

            if (double.IsNaN(parsed) || double.IsInfinity(parsed))
            {
                ReportFormulaErrorInMessage("Formula F returned an invalid numeric value");
                return false;
            }

            force = parsed;
            return true;
        }
        catch (Exception ex)
        {
            ReportFormulaErrorInMessage($"Parser error while evaluating formula F: {NormalizeErrorText(ex.Message)}");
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
    /// Shows parser/formula errors once in the message area.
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
    /// Replaces '^' by the NCalc power operator '**' so formulas like r^2 work.
    /// </summary>
    private static string NormalizeFormula(string formula)
    {
        if (string.IsNullOrWhiteSpace(formula))
        {
            return "0";
        }

        return formula.Replace("^", "**");
    }

    /// <summary>
    /// UpdatePositions
    /// Updates visual positions and sizes on the canvas (world -> screen)
    /// </summary>
    private void UpdatePositions(bool addTrailDot = true)
    {
        // Bodies are drawn in proportion to the zoom, so the contact radius matches the picture
        Sun.Width = Sun.Height = Math.Max(2 * SunRadius * viewScale, 6);
        Earth.Width = Earth.Height = Math.Max(2 * EarthRadius * viewScale, 4);

        // Position Sun (center of the circle)
        Point sunScreen = WorldToScreen(sunX, sunY);
        Canvas.SetLeft(Sun, sunScreen.X - Sun.Width / 2);
        Canvas.SetTop(Sun, sunScreen.Y - Sun.Height / 2);

        // Position Earth (center of the circle)
        Point earthScreen = WorldToScreen(earthX, earthY);
        Canvas.SetLeft(Earth, earthScreen.X - Earth.Width / 2);
        Canvas.SetTop(Earth, earthScreen.Y - Earth.Height / 2);

        if (addTrailDot)
        {
            AddTrailPoint(earthX, earthY);
        }

        // Log only every N frames to reduce overhead
        if (isRunning)
        {
            frameCounter++;
            if (frameCounter >= OutputEveryNFrames)
            {
                Output += $"Position: X={earthX:F1}, Y={earthY:F1}\n";
                frameCounter = 0;
            }
        }

        // The energy needs a numerical integral of the force: not on every frame
        diagnosticsCounter++;
        if (!isRunning || diagnosticsCounter % DiagnosticsEveryNFrames == 0)
        {
            UpdateDiagnostics();
        }
    }

    /// <summary>
    /// AddTrailPoint
    /// Appends a point (world coordinates) to the orbit trail polyline
    /// </summary>
    private void AddTrailPoint(double x, double y)
    {
        PointCollection points = TrailLine.Points;

        if (points.Count > 0)
        {
            // Skip points closer than half a screen pixel to the previous one
            Point last = points[points.Count - 1];
            double minDistance = 0.5 / viewScale;
            double ddx = x - last.X;
            double ddy = y - last.Y;
            if (ddx * ddx + ddy * ddy < minDistance * minDistance)
            {
                return;
            }
        }

        points.Add(new Point(x, y));

        while (points.Count > MaxTrailPoints)
        {
            points.RemoveAt(0);
        }
    }

    /// <summary>
    /// ClearTrail
    /// Removes the whole orbit trail
    /// </summary>
    private void ClearTrail()
    {
        TrailLine.Points.Clear();
    }

    /// <summary>
    /// WorldToScreen / ScreenToWorld / CanvasCenterWorld
    /// Conversion between simulation (world) and canvas (screen) coordinates.
    /// </summary>
    private Point WorldToScreen(double x, double y) =>
        new(x * viewScale + viewOffsetX, y * viewScale + viewOffsetY);

    private Point ScreenToWorld(Point screen) =>
        new((screen.X - viewOffsetX) / viewScale, (screen.Y - viewOffsetY) / viewScale);

    private Point CanvasCenterWorld() =>
        ScreenToWorld(new Point(SimulationCanvas.ActualWidth / 2, SimulationCanvas.ActualHeight / 2));

    /// <summary>
    /// ApplyViewTransform
    /// The trail lives in world coordinates and is moved/scaled by a render transform.
    /// </summary>
    private void ApplyViewTransform()
    {
        TrailLine.RenderTransform = new MatrixTransform(viewScale, 0, 0, viewScale, viewOffsetX, viewOffsetY);
        TrailLine.StrokeThickness = 1.5 / viewScale; // constant line width on screen
    }

    /// <summary>
    /// RefreshView
    /// </summary>
    private void RefreshView()
    {
        ApplyViewTransform();
        UpdatePositions(addTrailDot: false);
    }

    /// <summary>
    /// ResetView
    /// No zoom, no pan
    /// </summary>
    private void ResetView()
    {
        viewScale = 1.0;
        viewOffsetX = 0;
        viewOffsetY = 0;
        ApplyViewTransform();
    }

    /// <summary>
    /// FitView
    /// Zooms and pans so that Sun, Earth and the whole trail are visible.
    /// </summary>
    private void FitView()
    {
        double width = SimulationCanvas.ActualWidth;
        double height = SimulationCanvas.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        double minX = Math.Min(sunX, earthX);
        double maxX = Math.Max(sunX, earthX);
        double minY = Math.Min(sunY, earthY);
        double maxY = Math.Max(sunY, earthY);

        foreach (Point p in TrailLine.Points)
        {
            minX = Math.Min(minX, p.X);
            maxX = Math.Max(maxX, p.X);
            minY = Math.Min(minY, p.Y);
            maxY = Math.Max(maxY, p.Y);
        }

        double padding = SunRadius + 10;
        minX -= padding;
        maxX += padding;
        minY -= padding;
        maxY += padding;

        const double margin = 20;
        double scaleX = (width - 2 * margin) / (maxX - minX);
        double scaleY = (height - 2 * margin) / (maxY - minY);
        viewScale = Math.Clamp(Math.Min(scaleX, scaleY), MinViewScale, MaxViewScale);

        viewOffsetX = width / 2 - (minX + maxX) / 2 * viewScale;
        viewOffsetY = height / 2 - (minY + maxY) / 2 * viewScale;

        RefreshView();
    }

    /// <summary>
    /// ResetSimulationClock
    /// </summary>
    private void ResetSimulationClock()
    {
        simTime = 0;
        targetTime = 0;
        lastTimeStep = FixedTimeStep;
        lastStepsPerFrame = 0;
    }

    /// <summary>
    /// StopSimulation
    /// Stops a running simulation and reports the reason.
    /// </summary>
    private void StopSimulation(string message, string outputLine)
    {
        if (!isRunning)
        {
            return;
        }

        isRunning = false;
        CompositionTarget.Rendering -= CompositionTarget_Rendering;
        Message = message;
        Output += outputLine;
    }

    /// <summary>
    /// InitializeItemList
    /// Normalizes the list loaded from ItemList.xml: removes duplicates (formulas that differ
    /// only in white space or case; the first one is kept), puts the two commands at the end.
    /// On the very first start (no ItemList.xml yet) the default formulas are added.
    /// </summary>
    private void InitializeItemList(bool seedDefaults)
    {
        var formulas = new List<string>();
        var seen = new HashSet<string>();

        foreach (string item in ItemList)
        {
            if (!IsListCommand(item) && seen.Add(FormulaKey(item)))
            {
                formulas.Add(item);
            }
        }

        if (seedDefaults && formulas.Count == 0)
        {
            formulas.AddRange(ExampleFormulas);
        }

        FillItemList(formulas);
    }

    /// <summary>
    /// FillItemList
    /// Replaces the content of the list: the formulas followed by the two commands.
    /// </summary>
    private void FillItemList(IEnumerable<string> formulas)
    {
        ItemList.Clear();
        foreach (string formula in formulas)
        {
            ItemList.Add(formula);
        }

        ItemList.Add(ItemListToXml.DELETE_COMMAND);
        ItemList.Add(ItemListToXml.RESTORE_COMMAND);
    }

    /// <summary>
    /// DeleteAllItems
    /// "Delete All Items": empties the list. The active formula stays active.
    /// </summary>
    private void DeleteAllItems()
    {
        FillItemList(Enumerable.Empty<string>());

        selectedItem = string.Empty;
        OnPropertyChanged(nameof(SelectedItem));
        OnPropertyChanged(nameof(ForceFormulaInput)); // ComboBox shows the active formula again

        Message = "All formulas deleted (\"Restore Defaults\" brings the default list back)";
    }

    /// <summary>
    /// RestoreDefaultItems
    /// "Restore Defaults": the original list and the default formula.
    /// </summary>
    private void RestoreDefaultItems()
    {
        FillItemList(ExampleFormulas);

        ForceFormulaInput = DefaultForceFormulaInput;
        selectedItem = DefaultForceFormulaInput;
        OnPropertyChanged(nameof(SelectedItem));
        OnPropertyChanged(nameof(ForceFormulaInput));

        Message = "Default formula list restored";
    }

    /// <summary>
    /// IsListCommand
    /// The two special entries of the ComboBox list.
    /// </summary>
    private static bool IsListCommand(string? value)
    {
        return value == ItemListToXml.DELETE_COMMAND || value == ItemListToXml.RESTORE_COMMAND;
    }

    /// <summary>
    /// FormulaKey
    /// Formula without white space and case, to detect duplicates.
    /// </summary>
    private static string FormulaKey(string formula)
    {
        return string.Concat(formula.Where(c => !char.IsWhiteSpace(c))).ToLowerInvariant();
    }

    private enum StepResult
    {
        Ok,
        Failed,
        Collision
    }

    /// <summary>
    /// AdvanceOneStep
    /// One velocity-Verlet (kick-drift-kick) step with an adaptive step size dt.
    /// Second order and symplectic; for a central force the angular momentum is
    /// conserved exactly. The state is only changed if the step succeeds.
    /// </summary>
    private StepResult AdvanceOneStep(out double dt)
    {
        dt = 0;

        if (!TryComputeAcceleration(earthX, earthY, out double ax0, out double ay0))
        {
            return StepResult.Failed;
        }

        dt = ChooseTimeStep(ax0, ay0);

        double halfVx = earthSpeedX + 0.5 * ax0 * dt;
        double halfVy = earthSpeedY + 0.5 * ay0 * dt;

        double newX = earthX + halfVx * dt;
        double newY = earthY + halfVy * dt;

        // Contact with the Sun (only if approaching, so a body placed inside can still leave)
        double oldR = Math.Sqrt((earthX - sunX) * (earthX - sunX) + (earthY - sunY) * (earthY - sunY));
        double newR = Math.Sqrt((newX - sunX) * (newX - sunX) + (newY - sunY) * (newY - sunY));
        if (newR < SunRadius + EarthRadius && newR <= oldR)
        {
            return StepResult.Collision;
        }

        if (!TryComputeAcceleration(newX, newY, out double ax1, out double ay1))
        {
            return StepResult.Failed;
        }

        earthX = newX;
        earthY = newY;
        earthSpeedX = halfVx + 0.5 * ax1 * dt;
        earthSpeedY = halfVy + 0.5 * ay1 * dt;
        return StepResult.Ok;
    }

    /// <summary>
    /// ChooseTimeStep
    /// dt = eta * min(sqrt(r/a), r/v), limited to [MinTimeStep, FixedTimeStep].
    /// Short steps where the force changes quickly (close to the Sun), long steps far away.
    /// </summary>
    private double ChooseTimeStep(double ax, double ay)
    {
        double dx = earthX - sunX;
        double dy = earthY - sunY;
        double r = Math.Sqrt(dx * dx + dy * dy);
        double a = Math.Sqrt(ax * ax + ay * ay);
        double v = Math.Sqrt(earthSpeedX * earthSpeedX + earthSpeedY * earthSpeedY);

        double fallTime = a > 1e-12 ? Math.Sqrt(r / a) : double.MaxValue;
        double flightTime = v > 1e-12 ? r / v : double.MaxValue;

        double dt = AdaptiveEta * Math.Min(fallTime, flightTime);
        return Math.Clamp(dt, MinTimeStep, FixedTimeStep);
    }

    /// <summary>
    /// TryComputeAcceleration
    /// Acceleration of the Earth at (x, y) towards the (fixed) Sun: a = F(r) / m2
    /// with F from the user formula (default: gamma * m1 * m2 / r^2).
    /// </summary>
    private bool TryComputeAcceleration(double x, double y, out double ax, out double ay)
    {
        ax = 0;
        ay = 0;

        double dx = sunX - x;
        double dy = sunY - y;
        double rSquared = dx * dx + dy * dy;

        if (rSquared < 0.0001)
        {
            return false;
        }

        double r = Math.Sqrt(rSquared);
        if (!TryEvaluateForce(sunMass, earthMass, r, out double force))
        {
            return false;
        }

        double acceleration = force / earthMass;
        ax = acceleration * (dx / r);
        ay = acceleration * (dy / r);
        return true;
    }

    /// <summary>
    /// ResetDiagnosticReference
    /// The drift of L and E is measured from the next computed values.
    /// </summary>
    private void ResetDiagnosticReference()
    {
        referenceEnergy = double.NaN;
        referenceAngularMomentum = double.NaN;
    }

    /// <summary>
    /// TryComputePotential
    /// Potential energy per unit m2 at distance r, U(r) = integral from OrbitRadius to r of F(rho)/m2 drho
    /// (Simpson rule), U(OrbitRadius) = 0. Works for any central force formula.
    /// </summary>
    private bool TryComputePotential(double r, out double potential)
    {
        potential = 0;

        const int intervals = 100; // even number for Simpson
        double r0 = OrbitRadius;
        double h = (r - r0) / intervals;
        if (h == 0)
        {
            return true;
        }

        double sum = 0;
        for (int i = 0; i <= intervals; i++)
        {
            if (!TryEvaluateForce(sunMass, earthMass, r0 + i * h, out double force))
            {
                return false;
            }

            double weight = (i == 0 || i == intervals) ? 1 : (i % 2 == 1 ? 4 : 2);
            sum += weight * force / earthMass;
        }

        potential = sum * h / 3;
        return true;
    }

    /// <summary>
    /// FormatDrift
    /// Relative change of a conserved quantity since Start.
    /// </summary>
    private static string FormatDrift(double value, double reference)
    {
        if (double.IsNaN(reference))
        {
            return "-";
        }

        double drift = (value - reference) / Math.Max(Math.Abs(reference), 1e-9);
        return drift.ToString("0.0e+0", CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// UpdateDiagnostics
    /// Shows time, step, distance, speed and the conserved quantities (per unit m2).
    /// L is conserved for every central force, E for every force that only depends on r.
    /// A drift therefore shows numerical error, not physics.
    /// </summary>
    private void UpdateDiagnostics()
    {
        double dx = earthX - sunX;
        double dy = earthY - sunY;
        double r = Math.Sqrt(dx * dx + dy * dy);
        double speed = Math.Sqrt(earthSpeedX * earthSpeedX + earthSpeedY * earthSpeedY);
        double angularMomentum = dx * earthSpeedY - dy * earthSpeedX;

        bool hasEnergy = TryComputePotential(r, out double potential);
        double energy = 0.5 * speed * speed + potential;

        if (isRunning)
        {
            if (double.IsNaN(referenceAngularMomentum))
            {
                referenceAngularMomentum = angularMomentum;
            }

            if (double.IsNaN(referenceEnergy) && hasEnergy)
            {
                referenceEnergy = energy;
            }
        }

        string energyLine = hasEnergy
            ? $"E/m2={energy:F3}  dE/|E0|={FormatDrift(energy, referenceEnergy)}"
            : "E/m2=-";

        Diagnostics =
            $"t={simTime:F1}  dt={lastTimeStep:0.####}  steps/frame={lastStepsPerFrame}\n" +
            $"r={r:F1}  v={speed:F3}\n" +
            $"L/m2={angularMomentum:F2}  dL/L0={FormatDrift(angularMomentum, referenceAngularMomentum)}\n" +
            energyLine;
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