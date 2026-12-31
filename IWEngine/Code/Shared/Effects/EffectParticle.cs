namespace IWEngine;

/// <summary>What the particles of an effect are. The first ones have the numbers that newer games know them by.</summary>
public enum EffectShape { Billboard, Oriented, Tail, Trail, Cloud, Model, OmniLight, SpotLight, Sound, Mark, Runner, /* Not one of the newer games' */ Line = 100, Nothing }

/// <summary>A corner of what a trail looks like from the front, and where that is across its picture.</summary>
public readonly record struct TrailPart( float X, float Y, float Across );

/// <param name="Scroll">In how many milliseconds its picture passes by once.</param>
/// <param name="Repeat">After how many units its picture starts again.</param>
/// <param name="Split">How far apart its pieces are.</param>
/// <param name="Parts">Every two make a flat piece.</param>
public sealed record EffectTrail( int Scroll, int Repeat, int Split, TrailPart[] Parts );

/// <summary>A single thing that flies around. How it moves and what it looks like is up to each game.</summary>
abstract class EffectParticle( LiveEffect effect )
{
	protected const float SlowestBounce = 25;

	protected LiveEffect Effect => effect;
	/// <summary>Below zero until it's time to appear.</summary>
	public float Age { get; protected set; }
	public float Life { get; protected init; }
	public EffectShape Shape { get; protected init; }
	/// <summary>What it's drawn with, by name.</summary>
	public string Picture { get; protected init; }
	/// <summary>The model, sound or effect that it got.</summary>
	public string Name { get; protected init; }

	public Vector3 Position { get; protected set; }
	/// <summary>Where it's going, which stretched pictures point to.</summary>
	public Vector3 Direction { get; protected set; }
	public bool Started { get; protected set; }
	public bool Dead { get; protected set; }
	public SceneObject Object;

	/// <summary>The way it was sent off, which is how anything it plays is turned.</summary>
	public abstract Rotation Heading { get; }
	/// <summary>How what you see of it is turned.</summary>
	public abstract Rotation Facing { get; }
	/// <summary>Where the other end of a line is, or null when it goes both ways from its place, as long as it looks.</summary>
	public virtual Vector3? OtherEnd => null;
	/// <summary>Different for each one, for those that are many things at once.</summary>
	public int Seed => _seed;
	readonly int _seed = Game.Random.Int( 1, 1000000 );
	/// <summary>What a trail looks like, and how far along it this one is.</summary>
	public virtual EffectTrail Trail => null;
	public float Along;

	/// <summary>Move on, and tell the effect what comes of it.</summary>
	public abstract void Update( float delta );

	/// <summary>It was seen, and needn't be there any longer.</summary>
	public void Finish() => Age = Life;

	/// <summary>What it looks like now.</summary>
	/// <param name="glows">It adds light instead of covering what's behind it.</param>
	/// <param name="size">Half of its width and height, and for stretched ones how long it is.</param>
	/// <param name="scale">How large a model is.</param>
	public abstract Color Look( bool glows, out Vector2 size, out float scale, out float turn );

	/// <summary>The part of its picture to show now: left, top, right and bottom.</summary>
	public abstract Vector4 Frame( EffectPicture picture );

	/// <summary>What it bumped into on its way, if that's anything that doesn't move.</summary>
	protected SceneTraceResult? Bump( Vector3 before )
	{
		if ( before.Distance( Position ) < 0.05f ) return null;
		var hit = effect.Scene.Trace.Ray( before, Position ).WithoutTags( "player", "npc", "ragdoll", "debris", "trigger", "playerclip", "playercontroller" ).Run();
		return hit.Hit && !hit.StartedSolid ? hit : null;
	}

	/// <summary>One of the pictures that are next to and below each other.</summary>
	protected static Vector4 Cut( int number, int columns, int rows )
	{
		var (x, y) = (number % columns, number / columns);
		return new( (float)x / columns, (float)y / rows, (x + 1f) / columns, (y + 1f) / rows );
	}
}
