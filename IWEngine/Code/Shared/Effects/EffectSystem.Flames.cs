namespace IWEngine;

// The stream of a flamethrower, which the game makes by itself instead of from an effect
public sealed partial class EffectSystem
{
	const int FlameFrames = 44, MostFlames = 400, FlamesAtOnce = 5;
	const float FlameSpeed = 800, FlameLife = 0.5f, FlameTime = 0.1f, FlameSmall = 3, FlameBig = 42, FlameRise = 60;

	sealed class Flame
	{
		public IWMount Game;
		/// <summary>What the names of its pictures begin with.</summary>
		public string Pictures;
		public Vector3 From, Speed;
		public float Age, Life, Turn;
	}

	readonly List<Flame> _flames = [];

	/// <summary>Have a gust of fire come out of something, which lasts until the next one.</summary>
	/// <param name="pictures">What the names of its pictures begin with, before their number.</param>
	internal static void Spray( IWMount game, Scene scene, string pictures, Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer || Get( scene ) is not { } system || system._flames.Count >= MostFlames || game is not { IsMounted: true } ) return;
		float length = from.Distance( to );
		if ( length < 1 ) return;
		var way = (to - from) / length;
		for ( int i = 0; i < FlamesAtOnce; i++ )
			system._flames.Add( new() { Game = game, Pictures = pictures, From = from, Speed = way * FlameSpeed + Vector3.Random * 45, Age = -FlameTime * i / FlamesAtOnce, Life = MathF.Min( FlameLife, length / FlameSpeed + 0.06f ), Turn = Game.Random.Float( MathF.Tau ) } );
	}

	/// <summary>Have all of its pictures ready.</summary>
	internal static void PrepareFlames( IWMount game, string pictures )
	{
		for ( int i = 1; i <= FlameFrames; i++ ) game.Pictures?.Get( FrameOf( pictures, i ) );
	}

	/// <summary>They all give off light.</summary>
	static string FrameOf( string pictures, int number ) => $"{pictures}{number}{EffectPictures.Glow}";

	void CollectFlames( float delta, Vector3 eye )
	{
		foreach ( var flame in _flames )
		{
			flame.Age += delta;
			if ( flame.Age < 0 ) continue;
			float done = MathF.Min( 1, flame.Age / flame.Life ), far = flame.Age / FlameLife;
			if ( flame.Game.Pictures?.Get( FrameOf( flame.Pictures, 1 + Math.Min( FlameFrames - 1, (int)(far * FlameFrames) ) ) ) is not { Material: not null } picture ) continue;
			var at = flame.From + flame.Speed * flame.Age + Vector3.Up * FlameRise * far * far;
			byte light = (byte)(255 * MathF.Min( 1, (1 - done) * 4 ));
			_quads.Add( new Quad { Picture = picture, Shape = EffectShape.Billboard, Position = at, Size = MathX.Lerp( FlameSmall, FlameBig, far ), Turn = flame.Turn, Color = new Color32( light, light, light ), Frame = new( 0, 0, 1, 1 ), Distance = at.Distance( eye ) } );
		}
		_flames.RemoveAll( x => x.Age > x.Life );
	}
}
