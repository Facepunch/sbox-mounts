using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

// 41780E, 404030. Inputs and output vectors in PC world units.
// Keep the per-shot audio and cooldown draws inside the loop.
internal struct DestroyerGun
{
	internal static readonly Vector3 Anchor = new( 6000, -6000, 0 );
	internal float Cooldown;
	internal int Cursor;
	internal readonly record struct Bolt( int Slot, Vector3 Origin, Vector3 Direction, float Damage, float Pitch );
	internal int Step( float dt, bool enabled, bool mission, Vector3 target, Vector3 x, Vector3 y, Vector3 z,
		Func<float> roll, Bolt[] result )
	{
		if ( !enabled ) return 0;
		float distance2 = (target - Anchor).LengthSquared;
		if ( distance2 >= 25000000 )
		{
			if ( !mission ) return 0;
			float farY = 2000 * roll() - 1000;
			target = new Vector3( 2000 * roll() - 1000, farY, -1500 );
			x = Vector3.Forward;
			y = Vector3.Left;
			z = Vector3.Up;
		}
		Cooldown -= dt;
		if ( Cooldown > 0 ) return 0;
		bool near = distance2 < 9000000;
		// Only menu batteries blend the DATA06 and DATA30 emitter scales.
		// Ease across the PC tier boundary without changing the fire clock.
		float spread = 5;
		if ( !mission )
		{
			float t = Math.Clamp( (MathF.Sqrt( distance2 ) - 2000) / 2000, 0, 1 );
			spread = 1 + 4 * t * t * (3 - 2 * t);
		}
		int n = Math.Min( 4, (int)(4 * roll() + 1) );
		for ( int i = 0; i < n; ++i )
		{
			Vector3 origin = Anchor + new Vector3( 100 * roll() - 50, 600 * roll() - 300, 60 * roll() - 30 ) * spread;
			float dx = (50 + 10 * roll()) * (roll() < .5f ? -1 : 1);
			float dz = (30 + 10 * roll()) * (roll() < .5f ? -1 : 1);
			var point = target + x * dx - y * 30 + z * dz;
			result[i] = new Bolt( 26 + Cursor, origin, (point - origin).Normal, near ? 20 : 10, (.8f + .4f * roll()) * .25f );
			Cursor = (Cursor + 1) % 16;
			Cooldown = (.1f + .4f * roll()) * (near ? 2 : 8);
		}
		return n;
	}
}

public sealed class StarDestroyer : MountedNpc
{
	[Property] public bool Standalone { get; set; }
	[Property] public GameObject CollisionBody { get; set; }
	const float S = PcMeshes.Scale;
	StarDestroyerBank bank;
	DestroyerPlacement placement;
	DestroyerGun gun;
	readonly DestroyerGun.Bolt[] volley = new DestroyerGun.Bolt[4];
	Func<float> draw;
	int seed;
	SoundEvent laser;
	bool permitted;
	internal override bool CombatReady => permitted && bank is { Retired: false };
	float Roll()
	{
		seed = unchecked( seed * 1103515245 + 12345 );
		return MathF.Abs( (float)seed ) / 2147483648f;
	}

	// PC has a station-mounted firing script. No separate damage amount
	// or kill callback is established for the 1.12 model. Keep the sensing
	// actor separate from the world triangles and station objectives.
	protected override void OnDamaging( IDamageable.DamageEvent hit ) => hit.Cancelled = true;
	bool Bind()
	{
		bank = StarDestroyerBank.Current();
		if ( bank == null ) return false;
		GetComponent<ModelRenderer>().Model = bank.Hull;
		if ( Standalone ) placement = GetComponent<DestroyerPlacement>();
		if ( placement.IsValid() && !CollisionBody.IsValid() )
			CollisionBody = placement.AttachHull( bank );
		else if ( CollisionBody.IsValid() )
		{
			var shape = CollisionBody.GetComponent<PhysicsCollider>( true );
			shape.Enabled = false;
			shape.Physics = Standalone ? bank.MenuSolid : bank.Solid;
			shape.Enabled = true;
		}
		var sound = SoundFile.Load( "mount://sote/sounds/trbolasr.vsnd" );
		if ( sound?.IsValid == true ) laser = new SoundEvent { Sounds = [sound], MinDistance = 2000 * S,
			Distance = 4000 * S, DistanceAttenuation = true };
		if ( Networking.IsHost ) draw = Roll;
		permitted = Standalone;
		return true;
	}
	protected override void OnStart()
	{
		if ( Scene.IsEditor ) return;
		if ( !Bind() ) { if ( Networking.IsHost ) GameObject.Destroy(); return; }
		RegisterActor( 0 );
	}

	// A player-owned campaign Stft is the sole producer of 41780E.
	// Exterior includes the 6F2B3C and 4CB5E8 gates. Don't infer origin
	// from what scene the user entered or which other ships are present.
	internal SkyMotion Presentation;

	internal void SetVisible( bool visible )
	{
		var model = GetComponent<ModelRenderer>( true );
		if ( model.IsValid() && model.Enabled != visible ) model.Enabled = visible;
		if ( CollisionBody.IsValid() && CollisionBody.Enabled != visible ) CollisionBody.Enabled = visible;
	}

	internal void StepBattle( GameObject outrider, bool exterior, float timer, float dt )
	{
		if ( Standalone || !Active || !Networking.IsHost || Scene.IsEditor || bank is not { Retired: false } ) return;
		SetVisible( timer < 0 );
		permitted = exterior && timer < 0 && outrider.IsValid();
		if ( permitted && !ImperialTargets.IgnorePlayers ) FireAt( outrider, dt );
		Advance( dt );
	}

	void FireAt( GameObject target, float dt )
	{
		var local = WorldRotation.Inverse * target.WorldRotation;
		var at = DestroyerGun.Anchor + WorldRotation.Inverse * (target.WorldPosition - WorldPosition) / S;
		// OutriderAssets maps PC X to negative Left, Y to Forward, Z to Up.
		int count = gun.Step( dt, permitted, !Standalone, at, -local.Left, local.Forward, local.Up, draw, volley );
		for ( int i = 0; i < count; ++i )
		{
			var shot = volley[i];
			int slot = shot.Slot - 26;
			var atWorld = WorldPosition + WorldRotation * ((shot.Origin - DestroyerGun.Anchor) * S);
			var direction = WorldRotation * shot.Direction;
			if ( Standalone ) Launch( slot, atWorld, direction, shot.Damage, shot.Pitch );
			else
			{
				if ( Presentation.IsValid() ) SkyMotion.BatteryFire( Presentation.Id, slot, atWorld, direction, shot.Pitch );
				ShowShot( slot, atWorld, direction, shot.Damage, shot.Pitch );
			}
		}
	}

	protected override void OnUpdate()
	{
		if ( Scene.IsEditor ) return;
		if ( bank is { Retired: true } )
		{
			Release();
			if ( !Bind() ) { if ( Networking.IsHost ) GameObject.Destroy(); return; }
		}
		if ( bank == null ) return;
		if ( Standalone ) permitted = true;
		base.OnUpdate();
		if ( !Networking.IsHost ) { Advance( Time.Delta ); return; }
		if ( !Standalone ) return;
		var victim = ImperialTargets.Nearest( this, WorldPosition, Vector3.Zero, -1, 25000000 * S * S, false );
		if ( victim.IsValid() )
		{
			FireAt( victim.GameObject, Time.Delta );
			if ( placement.IsValid() ) placement.Dispatch( victim );
		}
		Advance( Time.Delta );
	}

	struct Flight
	{
		internal ModelRenderer Render;
		internal Vector3 Tail, Direction;
		internal float Life, Damage, Length;
		internal bool First, Contracting;
	}
	Flight[] slots;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Launch( int i, Vector3 origin, Vector3 direction, float amount, float pitch ) =>
		ShowShot( i, origin, direction, amount, pitch );

	internal void ShowShot( int i, Vector3 origin, Vector3 direction, float amount, float pitch )
	{
		if ( bank is not { Retired: false } || (uint)i >= 16 ) return;
		slots ??= new Flight[16];
		ref var shot = ref slots[i];
		if ( !shot.Render.IsValid() )
		{
			var child = new GameObject( GameObject, true, $"Blst {26 + i}" );
			child.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
			shot.Render = child.AddComponent<ModelRenderer>();
			shot.Render.Model = bank.Beam;
		}
		shot.Render.Enabled = true;
		shot.Render.WorldRotation = Rotation.LookAt( direction ) * Rotation.FromYaw( -90 );
		shot.Render.WorldPosition = shot.Tail = origin;
		shot.Render.WorldScale = new Vector3( 1, 500, 1 );
		shot.Render.GameObject.Transform.ClearInterpolation();
		shot.Direction = direction;
		shot.Length = 500;
		shot.Life = 6;
		shot.Damage = amount;
		shot.First = true;
		shot.Contracting = false;
		if ( laser != null && Sound.Play( laser, WorldPosition ) is {} handle )
		{
			handle.Pitch = pitch;
			handle.Volume = 25000f / 32700;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Impact( Vector3 position, bool terrain )
	{
		if ( !Standalone || bank is not { Retired: false } ) return;
		TieOrdnance.For( Scene ).Flash( position, 1 );
		if ( terrain && bank.SurfaceHit != null && Sound.Play( bank.SurfaceHit, position ) is {} sound )
		{
			sound.Pitch = .25f;
			sound.Volume = 17000f / 32700;
		}
	}

	void Advance( float dt )
	{
		if ( slots == null ) return;
		for ( int i = 0; i < slots.Length; ++i )
		{
			ref var b = ref slots[i];
			if ( !b.Render.IsValid() || !b.Render.Enabled ) continue;
			if ( !b.First && (b.Life -= dt) < 0 ) { b.Render.Enabled = false; continue; }
			float step = b.First ? b.Length : 6500 * dt;
			var motion = b.Direction * (step * S);
			if ( b.Contracting )
			{
				b.Tail += motion * 2;
				b.Length -= 2 * step;
			}
			else
			{
				var start = b.First ? b.Tail : b.Tail + b.Direction * (b.Length * S);
				if ( !b.First ) b.Tail += motion;
				b.First = false;
				var ray = Scene.Trace.Ray( start, start + motion ).IgnoreGameObjectHierarchy( GameObject );
				if ( CollisionBody.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( CollisionBody );
				var tr = ray.Run();
				if ( tr.Hit )
				{
					b.Contracting = true;
					if ( Standalone && Networking.IsHost )
						Impact( tr.EndPosition, (tr.Body?.BodyType == PhysicsBodyType.Static ||
							tr.GameObject.IsValid() && tr.GameObject.Tags.Has( "world" )) &&
							(!tr.GameObject.IsValid() || tr.GameObject.GetComponentInParent<IDamageable>() == null) );
					b.Length += (tr.EndPosition - start).Length / S - step;
					// 4011FC resolves a null shooter to the Blst itself.
					if ( Networking.IsHost && tr.GameObject.IsValid() && tr.GameObject.GetComponentInParent<IDamageable>() is { Health: > 0 } receiver )
						receiver.OnDamage( new DamageInfo( b.Damage, b.Render.GameObject, b.Render.GameObject )
							{ Origin = start, Position = tr.EndPosition, Normal = tr.Normal } );
				}
			}
			if ( b.Length <= 0 ) { b.Render.Enabled = false; continue; }
			b.Render.WorldPosition = b.Tail;
			b.Render.WorldScale = new Vector3( 1, b.Length, 1 );
		}
	}

	void Release()
	{
		permitted = false;
		draw = null;
		laser = null;
		bank = null;
		if ( slots != null )
			foreach ( var b in slots )
				if ( b.Render.IsValid() ) b.Render.GameObject.Destroy();
		slots = null;
	}
	protected override void OnDisabled()
	{
		permitted = false;
		if ( slots != null )
			foreach ( var b in slots )
				if ( b.Render.IsValid() ) b.Render.Enabled = false;
		base.OnDisabled();
	}
	protected override void OnDestroy()
	{
		Release();
		if ( CollisionBody.IsValid() ) CollisionBody.Destroy();
		CollisionBody = null;
		base.OnDestroy();
	}
}
