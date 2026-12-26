using BlackOps2.Formats;

namespace BlackOps2;

// The streaks of bullets: most fly along with the bullet, those of sniper rifles are smoke that stays for a while.
public sealed partial class EffectSystem
{
	const int MostStreaks = 200, SmokeType = 1;
	/// <summary>Streaks change color along the way, so they're drawn in as many pieces.</summary>
	const int FlyingPieces = 4, SmokePieces = 16;

	sealed class Streak
	{
		public ZoneTracer Look;
		public Vector3 From, Along;
		public float Length, Age;
		public bool IsSmoke => Look.Type == SmokeType;
		public float Life => IsSmoke ? Look.FadeTime : (Length + Look.Length) / Look.Speed;
	}

	readonly List<Streak> _streaks = [];

	/// <summary>Show a bullet on its way.</summary>
	internal static void Shoot( Scene scene, ZoneTracer look, Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer || Get( scene ) is not { } system || system._streaks.Count >= MostStreaks ) return;
		float length = from.Distance( to );
		if ( length > 1 ) system._streaks.Add( new() { Look = look, From = from, Along = (to - from) / length, Length = length } );
	}

	void CollectStreaks( GameMount mount, float delta, Vector3 eye )
	{
		foreach ( var streak in _streaks )
		{
			// From its end to its tip
			float end = 0, tip = MathF.Min( streak.Length, streak.Look.Length ), strength = 1;
			if ( streak.IsSmoke ) strength = 1 - streak.Age / streak.Life;
			else (end, tip) = (MathF.Max( 0, streak.Age * streak.Look.Speed - streak.Look.Length ), MathF.Min( streak.Length, streak.Age * streak.Look.Speed ));
			streak.Age += delta;
			if ( tip - end < 0.1f || strength <= 0 || mount.Pictures.Get( streak.Look.Material ) is not { Material: not null } picture ) continue;

			int pieces = streak.IsSmoke ? SmokePieces : FlyingPieces;
			float piece = (tip - end) / pieces;
			for ( int i = 0; i < pieces; i++ )
			{
				float middle = (i + 0.5f) / pieces;
				var color = ColorAt( streak.Look, middle );
				var place = streak.From + streak.Along * (end + piece * (i + 0.5f));
				_quads.Add( new Quad
				{
					Picture = picture,
					Shape = EffectShape.Line,
					Position = place,
					Along = streak.Along,
					Size = new( streak.Look.Width / 2, piece / 2 ),
					Color = color.WithAlpha( color.a * strength ).ToColor32(),
					Sideways = true,
					Frame = new( 0, (i + 1f) / pieces, 1, (float)i / pieces ),
					Distance = place.Distance( eye )
				} );
			}
		}
		_streaks.RemoveAll( x => x.Age > x.Life );
	}

	static Color ColorAt( ZoneTracer look, float along )
	{
		float at = along * (look.Colors.Length - 1);
		int first = Math.Min( (int)at, look.Colors.Length - 2 );
		var (a, b) = (look.Colors[first], look.Colors[first + 1]);
		return Color.Lerp( new( a.R, a.G, a.B, a.A ), new( b.R, b.G, b.B, b.A ), at - first );
	}
}
