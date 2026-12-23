namespace Marathon.Game;

/// <summary>
/// A round on its way from a gun. Everyone sees their own; only the shooter's (which knows its damage) hurts
/// anything, through the gun, so it goes the same way as any bullet.
/// </summary>
[Title( "Marathon Gun Round" ), Category( "Marathon" )]
public sealed class GunRound : Component
{
	const float Metre = GlowDrawing.Metre, Gravity = 9.81f * Metre;

	internal MarathonWeapon Gun;
	internal GunFlight Flight;
	/// <summary>Null when someone else fired it.</summary>
	internal float? Damage;
	internal Vector3 Velocity;
	/// <summary>Where the muzzle was: the round leaves the eye, and is drawn joining its path from there.</summary>
	internal Vector3 Muzzle;
	/// <summary>Bounces off walls, sticks to bodies and bursts when its time is up.</summary>
	internal bool Grenade;

	readonly List<(Vector3 At, float When)> path = [];
	readonly List<Vector3> trail = [];
	GlowDrawing drawing;
	Vector3 offset;
	float age, gone;
	bool stuck;

	protected override void OnStart()
	{
		offset = Muzzle - WorldPosition;
		if ( !Application.IsDedicatedServer ) drawing = new GlowDrawing( Scene.SceneWorld );
	}

	protected override void OnDestroy() => drawing?.Delete();

	protected override void OnUpdate()
	{
		float dt = Time.Delta;
		age += dt;
		if ( !Gun.IsValid() || Flight is null ) { GameObject.Destroy(); return; }
		if ( !stuck && Fly( dt ) ) return;
		if ( Grenade && age >= Disinjector.GrenadeFuse ) { Burst(); return; }
		if ( age > 10 ) { GameObject.Destroy(); return; }
		Draw();
	}

	/// <returns>True when the round has ended.</returns>
	bool Fly( float dt )
	{
		Velocity += Vector3.Down * Gravity * Flight.Gravity * dt;
		var step = Velocity * dt;
		float length = MathF.Min( step.Length, Flight.Range * Metre - gone );
		if ( length <= 0 ) { GameObject.Destroy(); return true; }
		var tr = Gun.TraceRound( new Ray( WorldPosition, step.Normal ), length, Grenade ? 2 : 1 );
		gone += length;
		if ( !tr.Hit ) { WorldPosition += step.Normal * length; return false; }

		if ( !Grenade )
		{
			Gun.RoundHit( tr, Damage );
			GameObject.Destroy();
			return true;
		}
		if ( MarathonEnemy.Living( tr.GameObject ) is not null )
		{
			WorldPosition = tr.EndPosition;
			GameObject.SetParent( tr.GameObject, true );
			stuck = true;
			return false;
		}
		WorldPosition = tr.EndPosition + tr.Normal * 0.5f;
		if ( Velocity.Length > 2 * Metre ) Audio.MarathonAudio.Post( Disinjector.Bounce, WorldPosition );
		Velocity = Vector3.Reflect( Velocity, tr.Normal ) * 0.5f;
		return false;
	}

	void Burst()
	{
		GelBurst.Show( Scene, WorldPosition );
		if ( Damage is not null ) Gun.GrenadeBurst( WorldPosition );
		GameObject.Destroy();
	}

	void Draw()
	{
		if ( drawing is null || Scene.Camera is not { } camera ) return;
		var at = WorldPosition + offset * MathF.Max( 0, 1 - age / 0.15f );
		drawing.Begin( at, camera.WorldPosition );
		if ( Grenade )
		{
			path.Add( (at, age) );
			while ( age - path[0].When > 0.25f ) path.RemoveAt( 0 );
			trail.Clear();
			foreach ( var (point, _) in path ) trail.Add( point );
			drawing.Tail( trail, 0.25f * Metre, Flight.Glow, 2, age );
			drawing.Glow( at, 0.5f * Metre, Flight.Glow, 6, age );
		}
		else
		{
			// As long as the way it goes in a fiftieth of a second.
			float length = MathF.Min( Velocity.Length * 0.02f, MathF.Max( gone, 1 ) );
			drawing.Streak( at - Velocity.Normal * length, at, 0.06f * Metre, Flight.Glow, 5 );
			drawing.Glow( at, 0.2f * Metre, Flight.Glow, 4, age );
		}
		drawing.End();
	}
}

/// <summary>A gel grenade going off: a flash, then gel that is eaten away.</summary>
[Title( "Marathon Gel Burst" ), Category( "Marathon" )]
public sealed class GelBurst : Component
{
	const float Metre = GlowDrawing.Metre, FlashTime = 0.15f, GelTime = 0.8f;

	readonly (Vector3 Way, float Size, float Turn)[] blobs = Enumerable.Range( 0, 10 )
		.Select( _ => (Vector3.Random.Normal, System.Random.Shared.Float( 0.75f, 1.25f ), System.Random.Shared.Float( 0, 6.28f )) ).ToArray();
	GlowDrawing drawing;
	float age;

	internal static void Show( Scene scene, Vector3 at )
	{
		if ( Application.IsDedicatedServer ) return;
		var go = scene.CreateObject();
		go.Name = "gel burst";
		go.NetworkMode = NetworkMode.Never;
		go.WorldPosition = at;
		go.Components.Create<GelBurst>();
		Audio.MarathonAudio.Post( Disinjector.Burst, at );
	}

	protected override void OnStart() => drawing = new GlowDrawing( Scene.SceneWorld );
	protected override void OnDestroy() => drawing?.Delete();

	protected override void OnUpdate()
	{
		age += Time.Delta;
		if ( age > GelTime ) { GameObject.Destroy(); return; }
		if ( drawing is null || Scene.Camera is not { } camera ) return;
		drawing.Begin( WorldPosition, camera.WorldPosition );
		float grown = 1 - MathF.Pow( 1 - age / GelTime, 4 ), radius = Disinjector.GrenadeRadius * Metre;
		foreach ( var (way, size, turn) in blobs )
			drawing.Splash( WorldPosition + way * radius * 0.5f * grown, size * radius * (0.3f + 0.7f * grown), turn, GunFlight.Gel, 1.5f, 1 - age / GelTime );
		if ( age < FlashTime ) drawing.Glow( WorldPosition, radius * 2, GunFlight.Gel, 8 * (1 - age / FlashTime), age );
		drawing.End();
	}
}
