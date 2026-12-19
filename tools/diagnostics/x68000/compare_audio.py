"""Compare 16-bit PCM WAV recordings of the same X68000 audio test."""

import argparse
import array
import math
import sys
import wave


def read_wav(path):
    with wave.open(str(path), "rb") as wav:
        channels = wav.getnchannels()
        if wav.getsampwidth() != 2 or channels not in (1, 2) or wav.getcomptype() != "NONE":
            raise ValueError(f"{path}: expected mono or stereo 16-bit PCM")
        rate = wav.getframerate()
        samples = array.array("h", wav.readframes(wav.getnframes()))
    if sys.byteorder != "little":
        samples.byteswap()
    if not samples:
        raise ValueError(f"{path}: empty recording")
    return rate, [samples[c::channels] for c in range(channels)]


def channel_stats(samples, rate):
    mean = sum(samples) / len(samples)
    rms = math.sqrt(sum((s - mean) ** 2 for s in samples) / len(samples))
    crossings = [i - 1 + (mean - samples[i - 1]) / (samples[i] - samples[i - 1])
                 for i in range(1, len(samples)) if samples[i - 1] <= mean < samples[i]]
    frequency = rate * (len(crossings) - 1) / (crossings[-1] - crossings[0]) if len(crossings) > 1 else None
    return mean, rms, frequency


def align(reference, actual, max_lag):
    # Positive lag means the recording starts later than the reference.
    # Sample a bounded window to keep correlation inexpensive for long recordings.
    length = min(len(reference), len(actual)) - 2 * max_lag
    if length < 32:
        raise ValueError("recordings too short for the requested lag")
    step = max(1, length // 2048)
    indices = range(max_lag, max_lag + min(length, 65536), step)
    ref = [reference[i] for i in indices]
    ref_mean = sum(ref) / len(ref)
    ref = [v - ref_mean for v in ref]
    ref_energy = sum(v * v for v in ref)
    if not ref_energy:
        raise ValueError("reference alignment window is silent")
    best = None
    for lag in range(-max_lag, max_lag + 1):
        values = [actual[i + lag] for i in indices]
        mean = sum(values) / len(values)
        energy = sum((v - mean) ** 2 for v in values)
        score = sum(a * (b - mean) for a, b in zip(ref, values)) / math.sqrt(ref_energy * energy) if energy else -1
        if best is None or score > best[1]:
            best = lag, score
    return best


def window_lags(reference, actual, max_lag, windows):
    length = min(len(reference), len(actual))
    if windows < 2 or length // windows < 2 * max_lag + 32:
        raise ValueError("recordings too short for the requested alignment windows")
    results = []
    for window in range(windows):
        start, end = length * window // windows, length * (window + 1) // windows
        lag, score = align(reference[start:end], actual[start:end], max_lag)
        results.append(((start + end - 1) / 2, lag, score))
    return results


def lag_drift_ppm(results):
    center = sum(x for x, _, _ in results) / len(results)
    mean_lag = sum(lag for _, lag, _ in results) / len(results)
    return 1_000_000 * sum((x - center) * (lag - mean_lag) for x, lag, _ in results) / sum(
        (x - center) ** 2 for x, _, _ in results)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", help="emulator WAV")
    parser.add_argument("recording", help="hardware WAV")
    parser.add_argument("--max-lag-ms", type=float, default=20, help="maximum alignment offset (default 20 ms)")
    parser.add_argument("--windows", type=int, default=0, help="estimate clock drift across this many windows (2–32)")
    args = parser.parse_args()
    try:
        rate, reference = read_wav(args.reference)
        other_rate, actual = read_wav(args.recording)
        if rate != other_rate or len(reference) != len(actual):
            raise ValueError("sample rates and channel counts must match")
        if not 0 <= args.max_lag_ms <= 100:
            raise ValueError("max lag must be between 0 and 100 ms")
        if args.windows != 0 and not 2 <= args.windows <= 32:
            raise ValueError("windows must be 0 or between 2 and 32")
        max_lag = round(rate * args.max_lag_ms / 1000)
        for channel, (expected, measured) in enumerate(zip(reference, actual), 1):
            if min(expected) == max(expected):
                lag, correlation = 0, None
            else:
                lag, correlation = align(expected, measured, max_lag)
            start = max(0, -lag)
            end = min(len(expected), len(measured) - lag)
            error = math.sqrt(sum((expected[i] - measured[i + lag]) ** 2 for i in range(start, end)) / (end - start))
            score = f"{correlation:.5f}" if correlation is not None else "unavailable (constant reference)"
            print(f"Channel {channel}: lag {lag} samples ({lag * 1000 / rate:.3f} ms), correlation {score}, RMS error {error:.2f}")
            if args.windows:
                results = window_lags(expected, measured, max_lag, args.windows)
                for number, (_, local_lag, local_score) in enumerate(results, 1):
                    print(f"  window {number}: lag {local_lag} samples, correlation {local_score:.5f}")
                print(f"  lag drift: {lag_drift_ppm(results):.2f} ppm")
            for label, samples in (("emulator", expected), ("hardware", measured)):
                mean, rms, frequency = channel_stats(samples, rate)
                hz = f"{frequency:.2f} Hz" if frequency is not None else "unavailable"
                print(f"  {label}: DC {mean:.2f}, AC RMS {rms:.2f}, rising-crossing frequency {hz}")
    except (OSError, EOFError, ValueError, wave.Error) as error:
        parser.error(str(error))


if __name__ == "__main__":
    main()
