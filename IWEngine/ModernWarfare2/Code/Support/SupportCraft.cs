namespace ModernWarfareTwo;

/// <summary>Where a map wants planes to be.</summary>
/// <param name="StrikeHigh">How high they fly with bombs, or null.</param>
/// <param name="Missiles">Where missiles from far away come from, with the way they go.</param>
sealed record SkyMarks( float? StrikeHigh, (Vector3 From, Vector3 To)[] Missiles )
{
	public static SkyMarks Read( IEnumerable<Dictionary<string, string>> things )
	{
		var all = things.Where( x => x.ContainsKey( "targetname" ) && x.ContainsKey( "origin" ) ).ToArray();
		Vector3? at( string name ) => all.FirstOrDefault( x => x["targetname"] == name ) is { } found ? Vector3.Parse( found["origin"] ) : null;
		return new( at( "airstrikeheight" )?.z, all.Where( x => x["targetname"] == "remoteMissileSpawn" && x.ContainsKey( "target" ) ).Select( x => (Vector3.Parse( x["origin"] ), at( x["target"] )) ).Where( x => x.Item2 is not null ).Select( x => (x.Item1, x.Item2.Value) ).ToArray() );
	}
}

/// <summary>Something that a player called and that others can shoot at. The host moves it, everyone shows it.</summary>
[Hide]
public abstract class SupportCraft : Component, Component.IDamageable
{
	/// <summary>Who called it, and which reward it is.</summary>
	[Sync( SyncFlags.FromHost )] public Guid Owner { get; set; }
	[Sync( SyncFlags.FromHost )] public string Kind { get; set; }

	/// <summary>How much it has taken so far.</summary>
	protected float Taken { get; private set; }
	protected int Life { get; private set; }
	bool _gone;

	protected static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	private protected static SoundLibrary Sounds => Application.IsDedicatedServer ? null : Mount?.Sounds;

	protected abstract float Health { get; }
	/// <summary>How much of a bullet gets through.</summary>
	protected virtual float BulletShare => 1;
	internal virtual bool IsUp => !_gone;
	internal virtual string MapPicture( bool own ) => null;
	/// <summary>Launchers can follow what flies.</summary>
	internal virtual bool CanBeLocked => false;
	/// <summary>A missile that looks for it goes for a light instead, as long as there is some.</summary>
	internal virtual bool TakesFlare() => false;
	internal virtual bool TurnsOnMap => true;
	internal virtual float SizeOnMap => 20;
	/// <summary>What whoever breaks it gets told, and the points for it.</summary>
	protected virtual (string Text, int Points) Prize => ("SPLASHES_DESTROYED_HELICOPTER", 200);
	/// <summary>What it does when it's broken, on the host.</summary>
	protected abstract void Fall();
	/// <summary>Go home, on the host.</summary>
	internal virtual void Leave() => GameObject.Destroy();
	/// <summary>Hit, but still there.</summary>
	protected virtual void Hurt( GameObject by ) { }

	private protected static T Make<T>( Scene scene, string name, string kind, Guid owner, int life, Transform at, string gun, Action<T> with = null ) where T : SupportCraft, new()
	{
		var thing = scene.CreateObject( false );
		thing.Name = name;
		thing.NetworkMode = NetworkMode.Object;
		thing.Flags |= GameObjectFlags.NotSaved;
		thing.WorldTransform = at;
		var craft = thing.AddComponent<T>();
		(craft.Kind, craft.Owner, craft.Life) = (kind, owner, life);
		if ( gun is not null ) SupportFire.On( thing, gun, kind, life );
		with?.Invoke( craft );
		thing.Enabled = true;
		thing.NetworkSpawn();
		return craft;
	}

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( IsProxy || _gone || Match.Current is not { } match || match.AreEnemies( Owner, damage.Attacker ) != true ) return;
		Taken += damage.Damage * (damage.Tags.Contains( "explosion" ) ? 1 : match.BulletsOn( damage.Attacker ) * BulletShare);
		match.MarkCraft( damage.Attacker, Taken >= Health );
		if ( Taken < Health ) Hurt( damage.Attacker );
		else Break( damage.Attacker );
	}

	/// <summary>It's over for this one, whether someone shot it down or its electronics are gone.</summary>
	internal void Break( GameObject by )
	{
		if ( _gone || IsProxy ) return;
		_gone = true;
		if ( by.IsValid() ) Match.Current?.Downed( by, Kind, Prize.Text, Prize.Points );
		Fall();
	}

	// Models

	internal static async Task<SkinnedModelRenderer> ShowModel( GameObject on, string name )
	{
		if ( Application.IsDedicatedServer || Mount?.FindModel( name ) is not { } path || await ModelLoader.LoadPreparedAsync( path ) is not { IsValid: true, IsError: false } model || !on.IsValid() ) return null;
		var renderer = on.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.CreateBoneObjects = false;
		return renderer;
	}

	/// <summary>Its looks, and something for bullets to hit.</summary>
	private protected async Task<SkinnedModelRenderer> Appear( string name, bool solid = true )
	{
		if ( Mount?.FindModel( name ) is not { } path || await ModelLoader.LoadPreparedAsync( path ) is not { IsValid: true, IsError: false } model || !this.IsValid() ) return null;
		if ( solid )
		{
			var box = AddComponent<ModelCollider>();
			(box.Model, box.Static) = (model, false);
			if ( model.Physics?.Parts.Count is null or 0 )
			{
				box.Destroy();
				var bounds = AddComponent<BoxCollider>();
				(bounds.Center, bounds.Scale) = (model.Bounds.Center, model.Bounds.Size * new Vector3( 0.7f, 0.4f, 0.6f ));
			}
		}
		return Application.IsDedicatedServer ? null : await ShowModel( GameObject, name );
	}

	private protected static Transform BoneOf( SkinnedModelRenderer body, string name, Transform otherwise ) => body.IsValid() && body.TryGetBoneTransform( name, out var place ) ? place.WithScale( 1 ) : otherwise;

	/// <summary>Let parts turn that have no animation of their own.</summary>
	private protected static void Turn( SkinnedModelRenderer body, params ReadOnlySpan<(string Bone, Rotation By)> turns )
	{
		if ( !body.IsValid() || body.SceneModel is not { } shown ) return;
		foreach ( var (name, by) in turns ) if ( body.Model.Bones.GetBone( name ) is { } bone ) shown.SetBoneOverride( bone.Index, bone.LocalTransform.WithRotation( bone.LocalTransform.Rotation * by ) );
	}

	// Shooting

	const float BulletReach = 12000;

	/// <summary>One bullet from here to there, on the host.</summary>
	private protected void Shoot( string weapon, Vector3 from, Vector3 aim, float spread, float? hurts = null )
	{
		if ( Mount?.WeaponOf( weapon ) is not { } gun || Match.Current is not { } match ) return;
		var way = ((aim - from).Normal + Vector3.Random * MathF.Tan( spread.DegreeToRadian() )).Normal;
		var hit = Scene.Trace.Ray( from, from + way * BulletReach ).IgnoreGameObjectHierarchy( GameObject ).UseHitboxes().WithCollisionRules( "bullet" ).WithoutTags( "playercontroller", "trigger", "playerclip", "projectile" ).Run();
		ShowShot( weapon, from, hit.EndPosition, hit.Normal, hit.Surface, hit.Hit );
		if ( !hit.Hit ) return;
		var attacker = match.BodyOf( Owner );
		if ( hit.GameObject.GetComponentInParent<IDamageable>() is { } victim )
		{
			var damage = new DamageInfo { Damage = hurts ?? gun.Damage, Attacker = attacker, Weapon = GameObject, Origin = from, Position = hit.HitPosition, Impulse = way * 3000 };
			damage.Tags.Add( "bullet" );
			victim.OnDamage( damage );
		}
		if ( gun.ExplosionRadius > 32 ) Blasts.Hurt( gun.ExplosionRadius, gun.ExplosionDamage, gun.ExplosionEdgeDamage, hit.HitPosition + hit.Normal * 2, GameObject, attacker, GameObject, float.MaxValue );
	}

	TimeSince _sinceGun = 1;
	/// <summary>The noise and the flash that come with its bullets.</summary>
	private protected virtual (string Sound, string Flash) Report => (null, "muzzleflashes/heavy");

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowShot( string weapon, Vector3 from, Vector3 to, Vector3 normal, Surface surface, bool lands )
	{
		if ( Application.IsDedicatedServer || Mount is not { } mount ) return;
		if ( _sinceGun > 0.05f )
		{
			_sinceGun = 0;
			mount.Sounds.PlayAt( mount.Sounds.FirstOf( Report.Sound, mount.WeaponOf( weapon )?.FireSound, "weap_cobra_20mm_fire_npc" ), from );
		}
		EffectSystem.Play( Scene, Report.Flash, new Transform( from, Rotation.LookAt( to - from ) ) );
		if ( mount.Guns.FirstOrDefault( x => x.Weapon.Class == 2 && x.Tracer is not null )?.Tracer is { } look ) EffectSystem.Shoot( Scene, look, from, to );
		if ( lands ) GunHit.Strike( Scene, mount, Ground.Piercing, surface, to, normal, true );
	}

	/// <summary>A loud end for something that flies.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	private protected void Blow( string effect, string sound, Vector3 at )
	{
		if ( Application.IsDedicatedServer ) return;
		Sounds?.PlayAt( sound, at );
		EffectSystem.Play( Scene, effect, at, Vector3.Up );
		StrikePlane.Shake( Scene, at, 3000 );
	}
}
