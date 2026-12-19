using System;
using System.Collections.Generic;
using System.IO;

namespace PerfectDark.Formats;

public sealed class PdRendered
{
	/// <summary>Left and right samples in turn.</summary>
	public short[] Stereo;

	public int Rate;

	/// <summary>The whole thing is meant to be played round and round.</summary>
	public bool Loops;
}

/// <summary>
/// Turns a song into sound by playing each note on its instrument's sample: at the note's pitch,
/// through the sample's fade-in and fade-out, as loud and as far left or right as the channel is
/// set. It is a plain player, not the console's: no reverb, and volume, pan and pitch bend are
/// taken as they stand when a note starts rather than followed while it sounds.
/// </summary>
public static class PdSynth
{
	const float Master = 0.35f, BendCents = 200;
	const double TailSeconds = 1, LongestRelease = 2;

	public static PdRendered Render( PdSong song, PdSoundBank bank, int rate, int bankRate, double maxSeconds )
	{
		// When each tick happens, in seconds, allowing for tempo changes.
		var tempoTicks = new List<int> { 0 };
		var tempoTimes = new List<double> { 0 };
		var tempoValues = new List<double> { 500000 };
		foreach ( var e in song.Events )
		{
			if ( e.Kind != PdSongEventKind.Tempo || e.A <= 0 ) continue;
			int last = tempoTicks.Count - 1;
			double at = tempoTimes[last] + (e.Tick - tempoTicks[last]) * tempoValues[last] / song.Division / 1e6;
			tempoTicks.Add( e.Tick );
			tempoTimes.Add( at );
			tempoValues.Add( e.A );
		}

		double TimeOf( long tick )
		{
			int i = tempoTicks.Count - 1;
			while ( i > 0 && tempoTicks[i] > tick ) i--;
			return tempoTimes[i] + (tick - tempoTicks[i]) * tempoValues[i] / song.Division / 1e6;
		}

		double seconds = TimeOf( song.LengthTicks ) + (song.Loops ? 0 : TailSeconds);
		if ( !song.Loops && TimeOf( song.LengthTicks ) + TailSeconds > maxSeconds ) seconds = maxSeconds;
		seconds = Math.Min( seconds, maxSeconds );
		int frames = Math.Max( (int)Math.Round( seconds * rate ), 1 );

		var left = new float[frames];
		var right = new float[frames];
		var decoded = new Dictionary<PdSoundInfo, PdSound>();

		var program = new int[16];
		var volume = new int[16];
		var pan = new int[16];
		var bend = new int[16];
		for ( int c = 0; c < 16; c++ ) (volume[c], pan[c], bend[c]) = (127, 64, 8192);

		foreach ( var e in song.Events )
		{
			int channel = e.Channel & 15;
			switch ( e.Kind )
			{
				case PdSongEventKind.Program: program[channel] = e.A; continue;
				case PdSongEventKind.Bend: bend[channel] = e.A; continue;
				case PdSongEventKind.Control:
					if ( e.A == 7 ) volume[channel] = e.B;
					else if ( e.A == 10 ) pan[channel] = e.B;
					continue;
				case PdSongEventKind.Note: break;
				default: continue;
			}

			if ( program[channel] < 0 || program[channel] >= bank.Instruments.Count ) continue;
			var instrument = bank.Instruments[program[channel]];

			PdSoundInfo info = null;
			foreach ( var candidate in instrument.Sounds )
			{
				if ( e.A < candidate.KeyMin || e.A > candidate.KeyMax || e.B < candidate.VelocityMin || e.B > candidate.VelocityMax ) continue;
				info = candidate;
				break;
			}
			if ( info is null ) continue;

			if ( !decoded.TryGetValue( info, out var sound ) )
			{
				try { sound = bank.Decode( info ); }
				catch ( InvalidDataException ) { sound = null; }
				decoded[info] = sound;
			}
			if ( sound is null || sound.Samples.Length == 0 ) continue;

			double cents = (e.A - info.KeyBase) * 100 + info.Detune + (bend[channel] - 8192) / 8192.0 * BendCents;
			double step = Math.Pow( 2, cents / 1200 ) * bankRate / rate;

			float gain = Master * (e.B / 127f) * (info.Volume / 127f) * (instrument.Volume / 127f) * (volume[channel] / 127f);
			double side = Math.Clamp( pan[channel] + info.Pan - 64, 0, 127 ) / 127.0;
			float gainLeft = gain * (float)Math.Cos( side * Math.PI / 2 ), gainRight = gain * (float)Math.Sin( side * Math.PI / 2 );
			if ( gainLeft < 1e-6f ) gainLeft = 0;
			if ( gainRight < 1e-6f ) gainRight = 0;

			double start = TimeOf( e.Tick ), held = TimeOf( (long)e.Tick + Math.Max( e.Duration, 0 ) ) - start;
			double attack = Math.Max( info.AttackTime, 0 ) / 1e6, decay = Math.Max( info.DecayTime, 0 ) / 1e6;
			double release = Math.Min( Math.Max( info.ReleaseTime, 0 ) / 1e6, LongestRelease );
			float attackLevel = info.AttackVolume / 127f, decayLevel = info.DecayVolume / 127f;

			int first = (int)Math.Round( start * rate );
			// No note sounds for longer than the whole piece: in a looping song it would only pile up on itself.
			int count = (int)Math.Min( Math.Ceiling( (held + release) * rate ), frames );
			double position = 0;
			float levelAtRelease = -1;

			for ( int i = 0; i < count; i++ )
			{
				double t = i / (double)rate;

				float level;
				if ( t < held )
				{
					if ( t < attack ) level = attackLevel * (float)(t / attack);
					else if ( t < attack + decay ) level = attackLevel + (decayLevel - attackLevel) * (float)((t - attack) / decay);
					else level = decayLevel;
				}
				else
				{
					if ( levelAtRelease < 0 )
					{
						double h = held;
						levelAtRelease = h < attack ? attackLevel * (float)(h / attack)
							: h < attack + decay ? attackLevel + (decayLevel - attackLevel) * (float)((h - attack) / decay)
							: decayLevel;
					}
					if ( release <= 0 ) break;
					level = levelAtRelease * (float)(1 - (t - held) / release);
					if ( level <= 0 ) break;
				}

				if ( sound.LoopStart >= 0 && position >= sound.LoopEnd )
					position = sound.LoopStart + (position - sound.LoopStart) % Math.Max( sound.LoopEnd - sound.LoopStart, 1 );

				int whole = (int)position;
				if ( whole >= sound.Samples.Length ) break;
				float a = sound.Samples[whole];
				float b = whole + 1 < sound.Samples.Length ? sound.Samples[whole + 1] : sound.LoopStart >= 0 ? sound.Samples[sound.LoopStart] : 0;
				float sample = (a + (b - a) * (float)(position - whole)) * level;
				position += step;

				int frame = first + i;
				if ( frame >= frames )
				{
					if ( !song.Loops ) break;
					frame %= frames;   // a looping song's last notes ring on into its start
				}
				left[frame] += sample * gainLeft;
				right[frame] += sample * gainRight;
			}
		}

		// Turn everything down together if the loudest moment would not fit.
		float peak = 0;
		for ( int i = 0; i < frames; i++ ) peak = Math.Max( peak, Math.Max( Math.Abs( left[i] ), Math.Abs( right[i] ) ) );
		float fit = peak > 31000 ? 31000 / peak : 1;

		var stereo = new short[frames * 2];
		for ( int i = 0; i < frames; i++ )
		{
			stereo[i * 2] = (short)(left[i] * fit);
			stereo[i * 2 + 1] = (short)(right[i] * fit);
		}

		return new PdRendered { Stereo = stereo, Rate = rate, Loops = song.Loops };
	}
}
