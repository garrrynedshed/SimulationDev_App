"""Ships with the application. The base class for custom elements, and the loader the application calls.

All times are in seconds.
"""
import random
import types


class Context:
    """What user code attached to any element can use. It cannot move entities: the element itself does that."""

    def __init__(self, host, seed):
        self._host = host
        self._seed = seed
        self.name = host.Name

    @property
    def now(self):
        return self._host.Now

    def stream(self, source):
        """A repeatable random number generator for one source of variation. Create it once and keep it."""
        return random.Random(f"{self._seed}/{source}")


class Element(Context):
    """Base class for an element written in Python.

    Set `ports` and `parameters`, then write on_enter(entity) and, if you use after(), on_timer(entity).
    """
    ports = ("Out",)
    parameters = {}

    def __init__(self, host, seed, values):
        super().__init__(host, seed)
        unknown = set(values) - set(self.parameters)
        if unknown:
            raise TypeError(f"unknown parameters: {', '.join(sorted(unknown))}")
        for name, value in {**self.parameters, **values}.items():
            setattr(self, name, value)
        self.setup()

    def setup(self):
        """Runs once before the simulation starts."""

    def on_enter(self, entity):
        raise NotImplementedError("write on_enter(self, entity)")

    def on_timer(self, entity):
        raise NotImplementedError("write on_timer(self, entity)")

    def after(self, seconds, entity):
        """Run on_timer(entity) after a delay."""
        self._host.After(seconds, entity)

    def send(self, entity, port):
        self._host.Send(entity, port)


def seed_shared(seed):
    random.seed(seed)


def _guard(function, host, path, fallback_line):
    """Report any mistake in user code with its line number, instead of letting it reach the application."""
    def call(*args):
        try:
            return function(*args)
        except BaseException as error:  # includes exit() and Stop
            line = fallback_line
            if isinstance(error, SyntaxError) and error.filename == path:
                line = error.lineno
            trace = error.__traceback__
            while trace:
                if trace.tb_frame.f_code.co_filename == path:
                    line = trace.tb_lineno
                trace = trace.tb_next
            host.Fail(line, f"{type(error).__name__}: {getattr(error, 'Message', error)}")
    return call


def _load(path):
    with open(path, encoding="utf-8") as file:
        source = file.read()
    module = types.ModuleType("user_code")
    exec(compile(source, path, "exec"), module.__dict__)
    return module


def create(host, path, seed, class_name, values):
    def build():
        cls = getattr(_load(path), class_name)
        element = cls(host, seed, dict(values))
        line = cls.__firstlineno__
        return (_guard(element.on_enter, host, path, line), _guard(element.on_timer, host, path, line), line, list(cls.ports))
    return _guard(build, host, path, 1)()


def attach(host, path, seed, class_name, values):
    def build():
        module = _load(path)
        element = Context(host, seed)

        def hook(name):
            function = getattr(module, name, None)
            if function is None:
                return None, 0
            line = function.__code__.co_firstlineno
            guarded = _guard(function, host, path, line)
            return (lambda entity: guarded(element, entity)), line
        enter, _ = hook("on_enter")
        leave, line = hook("on_exit")
        return enter, leave, line, []
    return _guard(build, host, path, 1)()
