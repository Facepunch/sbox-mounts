namespace IWEngine.WorldAtWar;

/// <param name="Voice">It comes out of the mouth, so only one at a time.</param>
public readonly record struct ZombieCue( float Time, string Sound, bool Voice );

/// <summary>What an NPC needs to know about one of its animations.</summary>
public sealed class ZombieClip
{
	public string Name { get; set; }
	public float Duration { get; set; }
	/// <summary>How fast the character moves in it. NPCs walk at this speed, so their feet don't slide.</summary>
	public float Speed { get; set; }
	/// <summary>When the animation leaves the body to physics.</summary>
	public float LimpAt { get; set; }
	/// <summary>When someone who climbs out of the ground is far enough out to fall on top of it.</summary>
	public float OutAt { get; set; }
	/// <summary>When whatever it pulls at comes off.</summary>
	public float BreaksAt { get; set; }
	/// <summary>Where the animation takes the whole body, at even steps from its start to its end.</summary>
	public List<Vector3> Way { get; set; } = [];
	/// <summary>When swings land, in seconds.</summary>
	public float[] Hits { get; set; } = [];
	/// <summary>Sounds and when to play them, in order.</summary>
	public List<ZombieCue> Cues { get; set; } = [];
}
