namespace CallOfDuty;

// The stream of a flamethrower, which the game makes by itself instead of from an effect
public sealed partial class EffectSystem
{
	const int FlameFrames = 44, MostFlames = 400, FlamesAtOnce = 5;
	const float FlameSpeed = 800, FlameLife = 0.5f, FlameTime = 0.1f, FlameSmall = 3, FlameBig = 42, FlameRise = 60;

	sealed class Flame
	{
		public Vector3 From, Speed;
		public float Age, Life, Turn;
	}

	readonly List<Flame> _flames = [];

	/// <summary>Have a gust of fire come out of something, which lasts until the next one.</summary>
	internal static void Spray( Scene scene, Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer || Get( scene ) is not { } system || system._flames.Count >= MostFlames ) return;
		float length = from.Distance( to );
		if ( length < 1 ) return;
		var way = (to - from) / length;
		for ( int i = 0; i < FlamesAtOnce; i++ )
			system._flames.Add( new() { From = from, Speed = way * FlameSpeed + Vector3.Random * 45, Age = -FlameTime * i / FlamesAtOnce, Life = MathF.Min( FlameLife, length / FlameSpeed + 0.06f ), Turn = Game.Random.Float( MathF.Tau ) } );
	}

	/// <summary>Have all of its pictures ready.</summary>
	internal static void PrepareFlames( EffectPictures pictures )
	{
		for ( int i = 1; i <= FlameFrames; i++ ) pictures.Get( $"flamethrowerFire{i}", true );
	}

	void CollectFlames( GameMount mount, float delta, Vector3 eye )
	{
		foreach ( var flame in _flames )
		{
			flame.Age += delta;
			if ( flame.Age < 0 ) continue;
			float done = MathF.Min( 1, flame.Age / flame.Life ), far = flame.Age / FlameLife;
			if ( mount.Pictures?.Get( $"flamethrowerFire{1 + Math.Min( FlameFrames - 1, (int)(far * FlameFrames) )}", true ) is not { Material: not null } picture ) continue;
			var at = flame.From + flame.Speed * flame.Age + Vector3.Up * FlameRise * far * far;
			byte light = (byte)(255 * MathF.Min( 1, (1 - done) * 4 ));
			_quads.Add( new Quad { Picture = picture, Shape = EffectShape.Billboard, Position = at, Size = MathX.Lerp( FlameSmall, FlameBig, far ), Turn = flame.Turn, Color = new Color32( light, light, light ), Frame = new( 0, 0, 1, 1 ), Distance = at.Distance( eye ) } );
		}
		_flames.RemoveAll( x => x.Age > x.Life );
	}
}
