namespace IWEngine;

/// <summary>What a flying bullet looks like.</summary>
/// <param name="Every">Only one out of this many bullets can be seen.</param>
sealed record GunTracer( string Picture, float Width, float Speed = 7500, float Length = 160, int Every = 5 );

// The streaks of bullets, which fly along with them
public sealed partial class EffectSystem
{
	const int MostStreaks = 200;

	sealed class Streak
	{
		public IWMount Game;
		public GunTracer Look;
		public Vector3 From, Along;
		public float Length, Age;
		public float Life => (Length + Look.Length) / Look.Speed;
	}

	readonly List<Streak> _streaks = [];

	/// <summary>Show a bullet on its way.</summary>
	internal static void Shoot( IWMount game, Scene scene, GunTracer look, Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer || Get( scene ) is not { } system || system._streaks.Count >= MostStreaks || game is not { IsMounted: true } || look is null || Replay.SeesStreak( game, from, to ) ) return;
		float length = from.Distance( to );
		if ( length > 1 ) system._streaks.Add( new() { Game = game, Look = look, From = from, Along = (to - from) / length, Length = length } );
	}

	void CollectStreaks( float delta, Vector3 eye )
	{
		foreach ( var streak in _streaks )
		{
			// From its end to its tip
			float end = MathF.Max( 0, streak.Age * streak.Look.Speed - streak.Look.Length ), tip = MathF.Min( streak.Length, streak.Age * streak.Look.Speed );
			streak.Age += delta;
			if ( tip - end < 0.1f || streak.Game.Pictures?.Get( streak.Look.Picture ) is not { Material: not null } picture ) continue;
			var place = streak.From + streak.Along * ((end + tip) / 2);
			_quads.Add( new Quad
			{
				Picture = picture,
				Shape = EffectShape.Line,
				Position = place,
				Along = streak.Along,
				Size = new( streak.Look.Width / 2, (tip - end) / 2 ),
				Color = Color.White.ToColor32(),
				Sideways = true,
				Frame = new( 0, 1, 1, 0 ),
				Distance = place.Distance( eye )
			} );
		}
		_streaks.RemoveAll( x => x.Age > x.Life );
	}
}
