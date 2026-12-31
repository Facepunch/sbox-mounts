using System;
using static System.Math;

namespace Descent;

// gmWolf3d/wolf3d/opl2. Scalar scheduling follows ProWolf3d dos_opl.cpp.
// Register, envelope, phase, feedback and noise history belong to one voice render.
internal sealed class Opl
{
	static readonly int[] Multiple = [1, 2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 20, 24, 24, 30, 30];
	static readonly int[] Block7 = [0, 48, 64, 74, 80, 86, 90, 94, 96, 100, 102, 104, 106, 108, 110, 112];
	static readonly int[] Drum = [16, 16, 1, 8, 4, 2];
	static readonly int[] Waves = new int[4096], Volume = new int[3073];
	static Opl()
	{
		var sine = new int[256];
		var exp = new int[256];
		for ( int i = 0; i < 256; i++ )
		{
			sine[i] = (int)Floor( -Log( Sin( (i + .5) * PI / 512 ) ) / Log( 2 ) * 256 + .5 );
			exp[i] = (int)Floor( (Pow( 2, i / 256d ) - 1) * 1024 + .5 );
		}
		for ( int a = 0; a <= 3072; a++ ) Volume[a] = (1024 + exp[255 - a % 256]) * 2 >> (a / 256);
		for ( int p = 0; p < 1024; p++ )
		{
			int h = p % 512, l = sine[h < 256 ? h : 511 - h];
			Waves[p] = p < 512 ? l : -l - 1;
			Waves[1024 + p] = p < 512 ? l : 32768;
			Waves[2048 + p] = l;
			Waves[3072 + p] = h < 256 ? sine[h] : 32768;
		}
	}

	sealed class Channel
	{
		internal int F, Octave, Feedback, KeyNumber;
		internal bool Key, Add;
	}
	enum Stage { Release, Attack, Decay, Sustain }
	sealed class Operator
	{
		internal int Flags, Scale, AttackDecay, SustainRelease, Wave, Attack, Decay, Release, Sustain;
		internal int Phase, Level = 511, Output, Older, Attenuation;
		internal readonly int[] Steps = new int[8];
		internal Stage State;
		internal bool Key;
	}
	readonly Operator[] ops = new Operator[18];
	readonly Channel[] channels = new Channel[9];
	readonly int[] phases = new int[18], levels = new int[18];
	int noteSelect, mode, clock, noise = 4106320, cymbal;
	bool waves;
	readonly int count;
	internal Opl( bool effect )
	{
		count = effect ? 2 : 18;
		for ( int i = 0; i < count; i++ ) ops[i] = new Operator();
		for ( int i = 0; i < count / 2; i++ ) channels[i] = new Channel();
		Write( 1, 32 );
	}

	internal void Write( int reg, int value )
	{
		if ( reg == 1 ) waves = (value & 32) != 0;
		else if ( reg == 8 ) noteSelect = value >> 6 & 1;
		else if ( reg == 189 ) mode = value;
		else if ( reg >= 160 && reg <= 200 && (reg & 15) < 9 )
		{
			var c = channels[reg & 15];
			if ( reg >= 192 ) { c.Feedback = value >> 1 & 7; c.Add = (value & 1) != 0; }
			else
			{
				if ( reg < 176 ) c.F = (c.F & 768) + value;
				else { c.F = (c.F & 255) + (value & 3) * 256; c.Octave = value >> 2 & 7; c.Key = (value & 32) != 0; }
				c.KeyNumber = c.Octave * 2 + (c.F >> (9 - noteSelect) & 1);
			}
		}
		else
		{
			int off = reg & 31;
			if ( off >= 24 || off % 8 > 5 ) return;
			int index = off / 8 * 6 + off % 8 % 3 * 2 + (off % 8 >= 3 ? 1 : 0);
			var o = ops[index];
			switch ( reg & 224 )
			{
				case 32: o.Flags = value; break;
				case 64: o.Scale = value; break;
				case 96: o.AttackDecay = value; break;
				case 128: o.SustainRelease = value; break;
				case 224: o.Wave = value & 3; break;
			}
		}
		for ( int i = 0; i < count; i++ )
		{
			var o = ops[i]; var c = channels[i / 2];
			int delta = (o.Flags & 16) != 0 ? c.KeyNumber : c.KeyNumber / 4;
			int Rate( int n ) => n == 0 ? 0 : n * 4 + delta;
			o.Attack = Rate( o.AttackDecay >> 4 );
			o.Decay = Rate( o.AttackDecay & 15 );
			o.Release = Rate( o.SustainRelease & 15 );
			o.Sustain = o.SustainRelease >> 4;
			if ( o.Sustain == 15 ) o.Sustain = 31;
			o.Key = c.Key || i >= 12 && (mode & 32) != 0 && (mode & Drum[i - 12]) != 0;
			int b = Max( 0, Block7[c.F / 64] - 16 * (7 - c.Octave) );
			o.Attenuation = (o.Scale & 63) * 32 + ((o.Scale >> 6) switch { 0 => 0, 1 => 8 * b, 2 => 4 * b, _ => 16 * b });
			for ( int p = 0; p < 8; p++ )
			{
				int f = c.F;
				if ( (o.Flags & 64) != 0 )
				{
					int d = c.F / 128;
					if ( p % 4 == 0 ) d = 0;
					else if ( p % 2 == 1 ) d /= 2;
					if ( (mode & 64) == 0 ) d /= 2;
					f += p >= 4 ? -d : d;
				}
				o.Steps[p] = (f << c.Octave) / 2 * Multiple[o.Flags & 15] / 2;
			}
		}
	}

	static int Increment( int rate, int frame )
	{
		if ( rate < 4 ) return 0;
		if ( rate >= 60 ) return 4;
		int major = rate / 4, minor = rate % 4, p = frame & 7;
		if ( major < 12 )
		{
			if ( frame < 4 ) return 0;
			int period = 1 << (13 - major), q = (frame - 4) % (4 * period);
			if ( q % period == period / 2 ) return 1;
			return (minor switch { 1 => q == 2 * period, 2 => q % (period * 2) == period, 3 => q != 0 && q % period == 0, _ => false }) ? 1 : 0;
		}
		if ( major == 12 )
			return p % 2 == 0 || (minor switch { 1 => p == 3, 2 => p % 4 == 3, 3 => p != 1, _ => false }) ? 1 : 0;
		int step = major == 13 ? 1 : 2;
		bool extra = frame == 2 && minor > 0 || (minor switch { 1 => p is 3 or 4, 2 => p is 0 or 3 or 4 or 7, 3 => p is not (1 or 2), _ => false });
		return extra ? step * 2 : step;
	}

	static int Circuit( int h, int c ) => (((h >> 2 ^ h >> 7) | (h >> 3 ^ c >> 3) | (h >> 3 ^ c >> 5)) & 1);
	static int Parity( int n )
	{
		n ^= n >> 16; n ^= n >> 8; n ^= n >> 4;
		return (0x6996 >> (n & 15)) & 1;
	}
	internal int Sample()
	{
		int vib = clock / 1024 % 8, am = clock / 64 % 210;
		am = (am > 105 ? 210 - am : am) / ((mode & 128) != 0 ? 4 : 16);
		for ( int i = 0; i < count; i++ )
		{
			var o = ops[i];
			int level = o.Level;
			phases[i] = o.Phase >> 9;
			levels[i] = (level + ((o.Flags & 128) != 0 ? am : 0)) * 8 + o.Attenuation;
			var stage = o.State;
			bool restart = o.Key && stage == Stage.Release, off = level >= 504;
			int rate = restart || stage == Stage.Attack ? o.Attack : stage == Stage.Decay ? o.Decay :
				stage == Stage.Sustain && (o.Flags & 32) != 0 ? 0 : o.Release;
			int inc = Increment( rate, clock + 1 );
			if ( restart && rate >= 60 ) level = 0;
			if ( stage != Stage.Attack && !restart && off ) level = 511;
			if ( stage == Stage.Attack )
			{
				if ( o.Level == 0 ) o.State = Stage.Decay;
				else if ( o.Key && rate < 60 && inc > 0 ) level -= ((o.Level + 1) * inc + 7) / 8;
			}
			else if ( stage == Stage.Decay && o.Level / 16 == o.Sustain ) o.State = Stage.Sustain;
			else if ( !off && !restart ) level += inc;
			o.Level = level & 511;
			if ( restart ) o.State = Stage.Attack;
			if ( !o.Key ) o.State = Stage.Release;
			o.Phase = ((restart ? 0 : o.Phase) + o.Steps[vib]) & 524287;
		}
		bool rhythm = (mode & 32) != 0;
		int mix = 0;
		for ( int i = 0; i < count; i++ )
		{
			var o = ops[i]; var c = channels[i / 2];
			int phase = phases[i], feedback = c.Feedback == 0 ? 0 : (o.Older + o.Output) >> (9 - c.Feedback);
			int weight;
			if ( rhythm && i == 14 )
			{
				int bit = Circuit( phase, cymbal );
				phase = bit * 512 + ((bit ^ Parity( noise & 8060655 )) == 1 ? 208 : 52) + feedback; weight = 2;
			}
			else if ( rhythm && i == 15 )
			{
				int h = phases[14] >> 8 & 1;
				phase = h * 512 + (h ^ (noise & 1)) * 256; weight = 2;
			}
			else if ( rhythm && i == 17 ) { phase = 128 + 512 * Circuit( phases[14], phase ); weight = 2; }
			else
			{
				bool mod = (i & 1) == 0;
				weight = rhythm && i >= 12 ? (i == 12 ? 0 : 2) : !mod || c.Add ? 1 : 0;
				phase += mod ? feedback : c.Add ? 0 : ops[i - 1].Output;
			}
			int wave = Waves[(waves ? o.Wave * 1024 : 0) + (phase & 1023)];
			int attenuation = (wave < 0 ? -wave - 1 : wave) + levels[i];
			int value = attenuation >= 3072 ? 0 : Volume[attenuation];
			o.Older = o.Output;
			o.Output = wave < 0 ? -value - 1 : value;
			mix += weight * o.Output;
		}
		if ( rhythm ) cymbal = phases[17];
		noise = ((noise << 1) & 8388607) + Parity( noise & 4194689 );
		clock++;
		return Clamp( mix, -32768, 32767 );
	}
}
