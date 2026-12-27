using NCalc;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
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
        set { SetField(ref forceFormulaInput, value, nameof(ForceFormulaInput)); }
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
            if (selectedItem != value)
            {
                selectedItem = value;
                if (selectedItem == ItemListToXml.DELETE_COMMAND)
                {
                    ItemList.Clear();
                    ItemList.Add(ItemListToXml.DELETE_COMMAND);
                }
                SetField(ref this.selectedItem, value, nameof(SelectedItem));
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

    // Fixed integration step in simulation time units. The physics does not depend
    // on the frame rate: each frame the elapsed time * timeScale is added to an
    // accumulator, which is consumed in steps of exactly FixedTimeStep.
    private const double FixedTimeStep = 0.05;
    private const int MaxStepsPerFrame = 1000; // safety limit against a spiral of death
    private double timeAccumulator;

    // Rendering-synchronized animation (instead of DispatcherTimer) for smoother motion
    private readonly Stopwatch animationStopwatch = new();
    private bool isRunning = false;

    // Frame counter for output (do not log on every frame)
    private int frameCounter = 0;
    private const int OutputEveryNFrames = 20; // Log only every 20 frames

    // Trail limit to avoid performance degradation during long runs
    private readonly Queue<Ellipse> trailDots = new();
    private const int MaxTrailDots = 1000;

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
        ItemList = ItemListToXml.Load(ref selectedItem);
        SelectedItem = selectedItem;
        ForceFormulaInput = DefaultForceFormulaInput;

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
            timeAccumulator = 0;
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
        ClearTrailDots();
        Message = "Trail dots cleared";
        Output += "--- Trail dots cleared ---\n";
    }

    /// <summary>
    /// Button_CenterEarth_Click
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Button_CenterEarth_Click(object sender, RoutedEventArgs e)
    {
        earthX = SimulationCanvas.ActualWidth / 2;
        earthY = SimulationCanvas.ActualHeight / 2;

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
        ClearTrailDots();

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

        // Place the Sun in the center of the canvas
        sunX = SimulationCanvas.ActualWidth / 2;
        sunY = SimulationCanvas.ActualHeight / 2;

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

        ClearTrailDots();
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
        if (string.IsNullOrWhiteSpace(newItemValue) || newItemValue == ItemListToXml.DELETE_COMMAND)
        {
            return;
        }

        if (!ItemList.Contains(newItemValue))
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

        Point mousePos = e.GetPosition(SimulationCanvas);
        double bodyCenterX = body == Sun ? sunX : earthX;
        double bodyCenterY = body == Sun ? sunY : earthY;

        dragOffsetX = bodyCenterX - mousePos.X;
        dragOffsetY = bodyCenterY - mousePos.Y;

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
    /// OnClosed
    /// Replaces the finalizer: finalizers are not run on process exit in .NET 5+,
    /// so saving and cleanup must happen here.
    /// </summary>
    protected override void OnClosed(EventArgs e)
    {
        CompositionTarget.Rendering -= CompositionTarget_Rendering;
        animationStopwatch.Stop();
        ItemListToXml.Save(SelectedItem, ItemList);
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

        timeAccumulator += elapsedSeconds * timeScale;

        int steps = 0;
        while (timeAccumulator >= FixedTimeStep && steps < MaxStepsPerFrame)
        {
            if (!StepSimulation(FixedTimeStep))
            {
                // Force/acceleration not computable (e.g. Earth on top of the Sun)
                timeAccumulator = 0;
                break;
            }

            timeAccumulator -= FixedTimeStep;
            steps++;
        }

        if (steps >= MaxStepsPerFrame)
        {
            timeAccumulator = 0; // discard what cannot be caught up
        }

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
    /// Updates visual positions on the canvas
    /// </summary>
    private void UpdatePositions(bool addTrailDot = true)
    {
        // Position Sun (center of the circle)
        Canvas.SetLeft(Sun, sunX - Sun.Width / 2);
        Canvas.SetTop(Sun, sunY - Sun.Height / 2);

        // Position Earth (center of the circle)
        Canvas.SetLeft(Earth, earthX - Earth.Width / 2);
        Canvas.SetTop(Earth, earthY - Earth.Height / 2);

        // Add trail point (small dot at current position)
        if (addTrailDot)
        {
            AddTrailDot(earthX, earthY);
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
        else
        {
            Output += $"Update: Earth at X={earthX:F0}, Y={earthY:F0}\n";
        }
    }

    /// <summary>
    /// AddTrailDot
    /// Adds a small dot to the orbit trail
    /// </summary>
    /// <param name="x">Earth X position</param>
    /// <param name="y">Earth Y position</param>
    private void AddTrailDot(double x, double y)
    {
        // Small point (2x2 pixels)
        Ellipse dot = new Ellipse
        {
            Width = 2,
            Height = 2,
            Fill = Brushes.LightBlue,
            Opacity = 0.6
        };

        // Set position on canvas (centered on Earth position)
        Canvas.SetLeft(dot, x - dot.Width / 2);
        Canvas.SetTop(dot, y - dot.Height / 2);

        // Add to canvas
        SimulationCanvas.Children.Add(dot);
        trailDots.Enqueue(dot);

        // Remove oldest points if max count is exceeded
        while (trailDots.Count > MaxTrailDots)
        {
            SimulationCanvas.Children.Remove(trailDots.Dequeue());
        }
    }

    /// <summary>
    /// ClearTrailDots
    /// Removes all trail points from the canvas (except Sun and Earth)
    /// </summary>
    private void ClearTrailDots()
    {
        // Build list of elements to remove
        var dotsToRemove = new List<UIElement>();

        foreach (UIElement child in SimulationCanvas.Children)
        {
            // Remove only ellipses that are not Sun or Earth
            if (child is Ellipse ellipse && ellipse != Sun && ellipse != Earth)
            {
                dotsToRemove.Add(ellipse);
            }
        }

        // Remove all collected points
        foreach (var dot in dotsToRemove)
        {
            SimulationCanvas.Children.Remove(dot);
        }

        trailDots.Clear();
    }

    /// <summary>
    /// StepSimulation
    /// One velocity-Verlet (kick-drift-kick) step with fixed time step dt.
    /// Second order and symplectic: far more accurate than Euler for orbits.
    /// The state is only changed if both accelerations could be computed.
    /// </summary>
    private bool StepSimulation(double dt)
    {
        if (!TryComputeAcceleration(earthX, earthY, out double ax0, out double ay0))
        {
            return false;
        }

        double halfVx = earthSpeedX + 0.5 * ax0 * dt;
        double halfVy = earthSpeedY + 0.5 * ay0 * dt;

        double newX = earthX + halfVx * dt;
        double newY = earthY + halfVy * dt;

        if (!TryComputeAcceleration(newX, newY, out double ax1, out double ay1))
        {
            return false;
        }

        earthX = newX;
        earthY = newY;
        earthSpeedX = halfVx + 0.5 * ax1 * dt;
        earthSpeedY = halfVy + 0.5 * ay1 * dt;
        return true;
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