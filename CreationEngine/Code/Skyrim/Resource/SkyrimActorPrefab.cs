using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Describes an actor for its prefab.
/// </summary>
public sealed class SkyrimActorPrefab( SkyrimPlugins plugins, ActorForm actor, RaceForm race, SkyrimClips clips, SkyrimSwings swings, string skeletonPath, string modelPath ) : ActorPrefab( modelPath )
{
	const float HealthPerLevel = 5;

	/// <summary>The weapon that it carries, or null if it has none.</summary>
	public WeaponForm Weapon { get; init; }

	/// <summary>How it moves with that out, or null if that's no different.</summary>
	public SkyrimArmedClips ArmedClips { get; init; }

	/// <summary>The path of what it shoots, or null if that's up to its weapon.</summary>
	public string Ammo { get; init; }

	protected override ActorDescription Describe()
	{
		var (walk, run) = plugins.ReadSpeeds( race );
		bool hostile = plugins.IsHostile( actor ), cowardly = actor.Confidence == 0;
		return new ActorDescription
		{
			Name = actor.Name,
			Scale = actor.Height * race.Heights[actor.IsFemale ? 1 : 0],
			Size = new NifSkeleton( Host.OpenNif( skeletonPath ) ).Extents * 2,
			CanMove = !race.IsImmobile,
			WalkSpeed = walk,
			RunSpeed = run,
			IsHostile = hostile,
			IsCowardly = cowardly,
			IsSkittish = !hostile && cowardly && race.Skeletons[0]?.Contains( "/character/" ) != true,
			Health = race.Health + actor.HealthOffset + (actor.Level - 1) * HealthPerLevel,
			Damage = race.UnarmedDamage,
			Reach = race.UnarmedReach,
			Moves = Moves( clips.Idle, clips.Walk, clips.Run, clips.TurnLeft, clips.TurnRight, clips.Attacks ),
			Weapon = Weapon is null ? null : SkyrimWeapons.PrefabPath( Weapon ),
			Ammo = Ammo,
			ArmedMoves = ArmedClips is { } armed ? ArmedMoves( armed ) : null
		};
	}

	CreationMoves ArmedMoves( SkyrimArmedClips armed )
	{
		var moves = Moves( armed.Idle, armed.Walk, armed.Run, armed.TurnLeft, armed.TurnRight, armed.Attacks );
		moves.Ranged = armed.Ranged is { } ranged ? swings.ReadRanged( ranged ) : null;
		return moves;
	}

	CreationMoves Moves( string idle, string walk, string run, string turnLeft, string turnRight, string[] attacks ) => new()
	{
		Idle = SkyrimClips.NameOf( idle ),
		Walk = SkyrimClips.NameOf( walk ),
		Run = SkyrimClips.NameOf( run ),
		TurnLeft = SkyrimClips.NameOf( turnLeft ),
		TurnRight = turnRight is null ? SkyrimClips.ReverseOf( turnLeft ) : SkyrimClips.NameOf( turnRight ),
		TurnLeftSpeed = TurnSpeed( turnLeft ),
		TurnRightSpeed = TurnSpeed( turnRight ?? turnLeft ),
		Attacks = attacks.Select( x => swings.Read( x ) ).ToList()
	};

	/// <summary>How many degrees a second an animation turns by.</summary>
	float TurnSpeed( string path ) => path is not null && HkxAnimation.ReadDuration( Host.ReadFile( path ) ) is > 0 and var duration ? SkyrimClips.TurnAngle( path ) / duration : 0;
}
