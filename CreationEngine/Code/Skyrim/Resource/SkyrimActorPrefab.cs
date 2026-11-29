using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Describes an actor for its prefab.
/// </summary>
public sealed class SkyrimActorPrefab( SkyrimPlugins plugins, ActorForm actor, RaceForm race, SkyrimClips clips, string skeletonPath, string modelPath ) : ActorPrefab( modelPath )
{
	const float HealthPerLevel = 5;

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
			Idle = SkyrimClips.NameOf( clips.Idle ),
			Walk = SkyrimClips.NameOf( clips.Walk ),
			Run = SkyrimClips.NameOf( clips.Run ),
			TurnLeft = SkyrimClips.NameOf( clips.TurnLeft ),
			TurnRight = clips.TurnRight is null ? SkyrimClips.ReverseOf( clips.TurnLeft ) : SkyrimClips.NameOf( clips.TurnRight ),
			TurnLeftSpeed = TurnSpeed( clips.TurnLeft ),
			TurnRightSpeed = TurnSpeed( clips.TurnRight ?? clips.TurnLeft ),
			Attacks = clips.Attacks.Select( x => (SkyrimClips.NameOf( x ), HkxAnimation.ReadDuration( Host.ReadFile( x ) )) ).ToArray()
		};
	}

	/// <summary>How many degrees a second an animation turns by.</summary>
	float TurnSpeed( string path ) => path is not null && HkxAnimation.ReadDuration( Host.ReadFile( path ) ) is > 0 and var duration ? SkyrimClips.TurnAngle( path ) / duration : 0;
}
