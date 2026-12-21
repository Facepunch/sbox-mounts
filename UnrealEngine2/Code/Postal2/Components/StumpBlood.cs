using Sandbox;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class StumpBlood : Component
{
	public record struct Effect( string Particles, string Blood, float Duration )
	{
		internal void Play( GameObject owner, string bone ) => PawnBlood.AttachedBurst( owner, bone, Particles, Blood, Duration );
	}
	float duration;
	TimeUntil expires, next;
	PawnBlood blood;

	internal static void StartSpraying( GameObject stump, PawnBlood blood, float duration )
	{
		// The particles can finish before the stump stops spotting nearby surfaces.
		var obj = new GameObject( stump, true, "Stump drips" ) { NetworkMode = NetworkMode.Never };
		var spray = obj.AddComponent<StumpBlood>();
		spray.blood = blood;
		spray.duration = duration;
	}

	protected override void OnStart()
	{
		expires = duration * Game.Random.Float( 1, 1.5f );
		next = Game.Random.Float( 0.2f, 1 );
	}

	protected override void OnUpdate()
	{
		if ( !blood.IsValid() ) return;
		if ( expires <= 0 ) { GameObject.Destroy(); return; }
		if ( next > 0 ) return;
		next = Game.Random.Float( 0.2f, 1 );
		var direction = WorldRotation.Forward + Vector3.Random.Normal * 0.1f;
		if ( direction.z < 0.7f ) direction.z -= 0.4f;
		var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + direction * (250 * Units.InchesPerUnit) ).IgnoreGameObjectHierarchy( GameObject.Root ).WithoutTags( "trigger" ).Run();
		if ( hit.Hit && hit.Body?.BodyType == PhysicsBodyType.Static ) blood.Floor.Place( hit.HitPosition, hit.Normal );
	}
}
