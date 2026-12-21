"""Nominal FDX INDEX/OUT45 model and analysis of normalized edge CSV."""

import csv
from collections import Counter
from fractions import Fraction
import io
from statistics import median

MARKERS = {"INDEX", "OUT45", "RESET", "SELECT5", "SELECT8", "DESELECT", "EJECT", "INSERT"}


def period_cycles(clock_hz, rpm):
    if clock_hz <= 0 or rpm <= 0:
        raise ValueError("Clock and RPM must be positive")
    return Fraction(clock_hz * 60, rpm)


def scenarios(period, phase):
    if not 0 <= phase < period:
        raise ValueError("Initial phase must be within one revolution")
    first = period - phase
    return {
        "before": [(first - 1, "OUT45")] if first >= 1 else [(0, "OUT45")],
        "on": [(first, "OUT45")],
        "after": [(first + 1, "OUT45")],
        "repeated": [(first / 4, "OUT45"), (first / 2, "OUT45"), (first * 3 / 2, "OUT45")],
        "no_index": [(0, "EJECT"), (first / 2, "OUT45")],
        "reset": [(first / 4, "OUT45"), (first / 2, "RESET"), (first / 2 + 1, "SELECT5")],
        "media": [(first / 4, "OUT45"), (first / 2, "EJECT"), (first * 3 / 2, "INSERT")],
        "eight": [(first / 4, "SELECT8"), (first / 2, "OUT45")],
        "switch": [(first / 4, "SELECT8"), (first / 2, "OUT45"), (first * 3 / 4, "SELECT5")],
        "deselect": [(first / 4, "OUT45"), (first / 2, "DESELECT"), (first * 3 / 4, "SELECT5")],
    }


def simulate(events, period, phase=0, horizon=None):
    """Mirror the C# nominal selected-drive phase and READY countdown in CPU cycles."""
    horizon = 5 * period if horizon is None else horizon
    if not 0 <= phase < period or horizon < 0:
        raise ValueError("Invalid phase or horizon")
    events = list(events)
    if any(t < 0 or t > horizon or s not in MARKERS - {"INDEX"} for t, s in events):
        raise ValueError("Invalid stimulus")
    if any(events[i][0] > events[i+1][0] for i in range(len(events)-1)):
        raise ValueError("Stimuli must be ordered")
    rows = []
    now, phase, remaining, selected, enabled = Fraction(0), Fraction(phase), 0, 0, True
    media = [True, True]  # Drive 0 is 5.25 inch, drive 1 is 8 inch.
    levels = {}

    def marker(signal):
        rows.extend([(now, signal, 1), (now, signal, 0)])

    def ready():
        present = enabled and media[selected]
        values = {"RY5": int(not (present and selected == 0 and remaining == 0)),
                  "RY8": int(not (present and selected == 1))}
        for signal, level in values.items():
            if levels.get(signal) != level:
                rows.append((now, signal, level))
                levels[signal] = level

    ready()
    marker("SELECT5")  # Initial configuration, not a measured port write.
    if phase == 0:
        marker("INDEX")  # Nominal phase origin, not a measured pulse width.
    pos = 0
    while now < horizon or pos < len(events):
        active = media[selected]
        index_at = now + period - phase if active else None
        expires = now + remaining if active and remaining else None
        stimulus = events[pos][0] if pos < len(events) else None
        target = min(t for t in (index_at, expires, stimulus, horizon) if t is not None)
        delta = target - now
        if active:
            phase = (phase + delta) % period
            remaining = max(0, remaining - delta)
        now = target
        # INDEX/expiry is processed before a CPU OUT at the same cycle.
        if target == index_at:
            marker("INDEX")
        ready()
        while pos < len(events) and events[pos][0] == now:
            signal = events[pos][1]
            marker(signal)
            if signal == "OUT45":
                remaining = period - phase
            elif signal in ("SELECT5", "SELECT8", "DESELECT"):
                new = 0 if signal == "SELECT5" else 1 if signal == "SELECT8" else selected
                if new != selected:
                    phase = 0
                    if remaining:
                        remaining = period
                selected, enabled = new, signal != "DESELECT"
            elif signal in ("EJECT", "INSERT"):
                media[selected] = signal == "INSERT"
                phase = 0
                if remaining:
                    remaining = period
            elif signal == "RESET":
                selected, enabled, phase, remaining = 0, False, 0, 0
            ready()
            pos += 1
        if now == horizon and pos == len(events):
            break
    return rows


def csv_bytes(trials, clock_hz):
    stream = io.StringIO(newline="")
    writer = csv.writer(stream, lineterminator="\n")
    writer.writerow(("trial", "signal", "t_ns", "level"))
    for trial, rows in trials.items():
        for cycle, signal, level in rows:
            time = Fraction(cycle) * 1_000_000_000 / clock_hz
            ns = -(-time.numerator // time.denominator)
            writer.writerow((trial, signal, ns, level))
    return stream.getvalue().encode("utf-8")


def read_csv(data):
    reader = csv.DictReader(io.StringIO(data.decode("utf-8-sig"), newline=""))
    if reader.fieldnames != ["trial", "signal", "t_ns", "level"]:
        raise ValueError("Expected trial,signal,t_ns,level")
    trials = {}
    for row in reader:
        try:
            trial, signal = row["trial"], row["signal"]
            time, level = int(row["t_ns"]), int(row["level"])
            if not trial or not signal or time < 0 or level not in (0, 1) or None in row:
                raise ValueError()
        except (ValueError, TypeError) as error:
            raise ValueError(f"Invalid CSV row {reader.line_num}") from error
        rows = trials.setdefault(trial, [])
        if rows and time < rows[-1][0]:
            raise ValueError(f"Time decreases in trial {trial}")
        rows.append((time, signal, level))
    return trials


def analyze(trials, resolution_ns=None, initial_drive="unknown"):
    if resolution_ns is not None and resolution_ns <= 0:
        raise ValueError("Resolution must be positive")
    if initial_drive not in ("5", "8", "unknown"):
        raise ValueError("Invalid initial drive")
    episodes = []
    trial_errors = {}
    boundaries = {"OUT45", "RESET", "EJECT", "INSERT", "SELECT5", "SELECT8", "DESELECT"}
    for trial, rows in trials.items():
        prior = {}
        edges = []
        for time, signal, level in rows:
            old = prior.get(signal, 0 if signal in MARKERS else None)
            prior[signal] = level
            if old != level and old is not None:
                edges.append((time, signal, level))
        if not any(signal == "OUT45" and level == 1 for _, signal, level in edges):
            trial_errors[trial] = ["missing_out45"]
        drive = initial_drive
        for i, (out, signal, level) in enumerate(edges):
            if level == 1 and signal in ("SELECT5", "SELECT8", "DESELECT"):
                drive = {"SELECT5": "5", "SELECT8": "8", "DESELECT": "unknown"}[signal]
            if signal != "OUT45" or level != 1:
                continue
            window = []
            stop = None
            for event in edges[i+1:]:
                t, s, v = event
                if s in boundaries and v == 1:
                    stop = s
                    break
                window.append(event)
            index = next((t for t, s, v in window if s == "INDEX" and v == 1), None)
            ready = next((t for t, s, v in window if s == "RY5" and v == 0), None)
            errors = []
            complete = index is not None and (drive == "8" or ready is not None)
            if stop == "OUT45" and not complete:
                errors.append("superseded")
            elif stop is not None and not complete:
                errors.append("interrupted:" + stop)
            if index is None and not errors:
                errors.append("missing_index")
            if drive == "unknown":
                errors.append("unknown_drive")
            elif drive == "5":
                if ready is None and not errors:
                    errors.append("missing_ry5")
                elif ready is not None and index is not None and ready < index:
                    errors.append("ry5_before_index")
            ry8 = [t for t, s, _ in window if s == "RY8"]
            episodes.append({"trial": trial, "out_ns": out, "drive": drive, "index_ns": index,
                             "ry5_ns": ready, "out_to_index_ns": None if index is None else index-out,
                             "index_to_ry5_ns": None if index is None or ready is None else ready-index,
                             "out_to_ry5_ns": None if ready is None else ready-out,
                             "ry8_edges_ns": ry8, "errors": errors})
    stats = {}
    for key in ("out_to_index_ns", "index_to_ry5_ns", "out_to_ry5_ns"):
        values = [e[key] for e in episodes if not e["errors"] and e[key] is not None]
        stats[key] = ({"n": len(values), "min": min(values), "median": median(values), "max": max(values)}
                      if values else {"n": 0})
    errors = Counter(error for episode in episodes for error in episode["errors"])
    errors.update(error for items in trial_errors.values() for error in items)
    return {"resolution_ns": resolution_ns, "trials": len(trials), "episodes": episodes,
            "delays": stats, "trial_errors": trial_errors, "errors": dict(sorted(errors.items()))}
