// R6 feasibility prototype: runs user Python inside this process through Python.NET. Not product code.
using System.Runtime.InteropServices;
using Python.Runtime;

namespace Sim;

public sealed class UserCodeException(string element, string file, int line, string message)
    : Exception($"{element}: {Path.GetFileName(file)}, line {line}: {message}")
{
    public string Element => element;
    public int Line => line;
}

public static class PythonHost
{
    internal static PyObject Kit = null!;

    [DllImport("ucrtbase", CharSet = CharSet.Unicode)]
    private static extern int _wputenv_s(string name, string value);

    public static void Start(string home, string codeFolder)
    {
        // Set in the C runtime, because that is where Python looks. A fixed hash seed makes the order of
        // Python sets repeatable between processes. The rest keeps the PC's own Python settings out.
        foreach (var (name, value) in new[] { ("PYTHONHASHSEED", "0"), ("PYTHONNOUSERSITE", "1"), ("PYTHONPATH", ""), ("PYTHONHOME", "") })
            if (_wputenv_s(name, value) != 0) throw new InvalidOperationException($"Could not set {name}.");
        Runtime.PythonDLL = Path.Combine(home, "python314.dll");
        PythonEngine.PythonHome = home;
        PythonEngine.Initialize();
        using (dynamic sys = Py.Import("sys")) sys.path.insert(0, codeFolder);
        Kit = Py.Import("simkit");
        PythonEngine.BeginAllowThreads();
    }
}

/// Python for one simulation run, on one thread. Holds Python's lock (the GIL) until disposed, because taking
/// it again for every call would be slower. Python.NET releases the lock by itself while Python calls a C# method. User files are loaded afresh, so nothing carries over between runs.
public sealed class PythonSession : IDisposable
{
    private readonly Simulation sim;
    private readonly Py.GILState gil = Py.GIL();
    private readonly ulong thread = PythonEngine.GetPythonThreadID();
    private readonly List<PyObject> owned = [];
    private bool calling;
    private UserCodeException? failure;

    public PythonSession(Simulation sim)
    {
        this.sim = sim;
        // For user code that uses Python's shared random module instead of element.stream().
        using var seed = new PyInt(sim.Stream("python shared random").Next());
        PythonHost.Kit.InvokeMethod("seed_shared", seed).Dispose();
    }

    /// Safe from any other thread. Interrupts user code that is running, such as an endless loop.
    public void Stop()
    {
        sim.StopRequested = true;
        using (Py.GIL()) if (calling) PythonEngine.Interrupt(thread);
    }

    /// Runs on_enter and on_exit from a Python file when entities enter and leave an element.
    public void Attach(Element element, string file)
    {
        var code = Load("attach", element, file);
        if (code.Enter != null) element.OnEnter = e => Call(code.Enter, e)?.Dispose();
        if (code.Exit == null) return;
        element.OnExit = e =>
        {
            using var result = Call(code.Exit, e);
            if (result == null || result.IsNone()) return null;
            string port = result.ToString()!;
            return element.IsConnected(port) ? port
                : throw new UserCodeException(element.Name, file, code.ExitLine, $"on_exit returned '{port}', which is not a connected port.");
        };
    }

    internal (PyObject? Enter, PyObject? Exit, int ExitLine, string[] Ports) Load(string function, Element element, string file,
        string className = "", Dictionary<string, object>? values = null)
    {
        using var settings = new PyDict();
        foreach (var (name, value) in values ?? []) { using var v = value.ToPython(); settings[name] = v; }
        using PyObject host = new ElementHost(this, element, file).ToPython(), path = new PyString(file), cls = new PyString(className),
            seed = new PyInt(element.Sim.Stream(element.Name + "/python").Next()), loader = PythonHost.Kit.GetAttr(function);
        using var loaded = Invoke(loader, host, path, seed, cls, settings)!;
        PyObject? Keep(int i) { var o = loaded[i]; owned.Add(o); return o.IsNone() ? null : o; }
        return (Keep(0), Keep(1), loaded[2].As<int>(), loaded[3].As<string[]>());
    }

    internal PyObject? Call(PyObject function, Entity entity)
    {
        using var e = entity.ToPython();
        return Invoke(function, e);
    }

    private PyObject? Invoke(PyObject function, params PyObject[] args)
    {
        bool outer = calling;
        calling = true;
        PyObject? result = null;
        try { result = function.Invoke(args); }
        catch (Exception) when (sim.StopRequested) { } // the interrupt landed just outside the user's own code
        finally { calling = outer; }
        if (sim.StopRequested) { result?.Dispose(); throw new OperationCanceledException("Run stopped."); }
        if (failure != null) { result?.Dispose(); throw failure; }
        return result;
    }

    internal void Fail(string element, string file, int line, string message) => failure ??= new(element, file, line, message);

    public void Dispose()
    {
        // An interrupt that arrived too late must not hit the next run, so let it fire here.
        if (sim.StopRequested) try { PythonEngine.Exec("for _ in range(1000): pass"); } catch (Exception) { }
        foreach (var o in owned) o.Dispose();
        gil.Dispose();
    }
}

/// What Python code can reach from an element. simkit.py wraps this in friendlier names.
public sealed class ElementHost(PythonSession session, Element element, string file)
{
    public string Name => element.Name;
    public double Now => element.Sim.Now / 1e6;
    public void Send(Entity entity, string port)
    {
        // OnExit may run Python, and Python.NET has released Python's lock during this call.
        // Running Python without the lock crashes the whole process.
        using (element.OnExit != null ? Py.GIL() : null) element.Send(entity, port);
    }
    public void After(double seconds, Entity entity)
    {
        if (!(seconds >= 0 && seconds < 1e12)) throw new ArgumentException($"{seconds} is not a valid delay in seconds.");
        if (entity.At != element) throw new InvalidOperationException($"Entity {entity.Id} is not in {element.Name}.");
        element.Sim.Schedule(Simulation.ToMicroseconds(seconds), element, entity);
    }
    public void Fail(int line, string message) => session.Fail(element.Name, file, line, message);
}

/// An element whose whole behaviour is a class in a Python file.
public sealed class PythonElement : Element
{
    private readonly PythonSession session;
    private readonly PyObject? enter, timer;
    public override IReadOnlyCollection<string> Ports { get; }

    public PythonElement(PythonSession session, Simulation sim, string name, string file, string className, Dictionary<string, object> values)
        : base(sim, name)
    {
        this.session = session;
        (enter, timer, _, Ports) = session.Load("create", this, file, className, values);
    }
    protected override void Arrive(Entity entity) => session.Call(enter!, entity)?.Dispose();
    internal override void Timer(Entity? entity) => session.Call(timer!, entity!)?.Dispose();
}
