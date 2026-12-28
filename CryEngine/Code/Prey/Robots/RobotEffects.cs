using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Prey;

/// <summary>What robots fire: lightning, bullets, rays and flames, made with what comes with s&amp;box. Each machine shows its own.</summary>
internal static class RobotEffects
{
	public static readonly Color Electric = new( 0.3f, 0.65f, 1 ), Laser = new( 1, 0.12f, 0.04f ), Scan = new( 0.25f, 0.6f, 1 ), Muzzle = new( 1, 0.72f, 0.35f );

	static GameObject Make( Scene scene, Vector3 at, float lasts )
	{
		var go = scene.CreateObject( true );
		go.Name = "Robot effect";
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldPosition = at;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = lasts;
		return go;
	}

	static Texture soft;

	/// <summary>Bright along its middle and nothing at its edges, so that a ray doesn't look like a ribbon.</summary>
	static Texture Soft
	{
		get
		{
			if ( soft.IsValid() )
				return soft;
			const int wide = 64, high = 4;
			var data = new byte[wide * high * 4];
			for ( int i = 0; i < wide * high; i++ )
			{
				float off = ((i % wide) + 0.5f) / wide * 2 - 1;
				float bright = MathF.Max( MathF.Exp( -off * off * 5 ) - 0.007f, 0 );
				data[i * 4] = data[i * 4 + 1] = data[i * 4 + 2] = data[i * 4 + 3] = (byte)(bright * 255);
			}
			return soft = Texture.Create( wide, high ).WithData( data ).Finish();
		}
	}

	public static LineRenderer Line( GameObject parent, Color color, float width )
	{
		// Made while it's off, so that it's never seen without its points
		var go = new GameObject( parent, false, "line" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var line = go.AddComponent<LineRenderer>();
		line.UseVectorPoints = true;
		line.VectorPoints = new List<Vector3>();
		line.Color = color;
		line.Width = width;
		line.Texturing = line.Texturing with { Texture = Soft };
		line.Additive = true;
		line.Opaque = false;
		line.CastShadows = false;
		line.Lighting = false;
		return line;
	}

	public static void Draw( LineRenderer line, params Vector3[] points )
	{
		if ( !line.IsValid() )
			return;
		line.VectorPoints = points.ToList();
		line.GameObject.Enabled = true;
	}

	/// <summary>A flash of lightning from one place to another.</summary>
	public static void Bolt( Scene scene, Vector3 from, Vector3 to )
	{
		if ( Application.IsDedicatedServer )
			return;
		var go = Make( scene, from, 1.2f );
		go.AddComponent<RobotBolt>().Set( from, to );
		var end = Make( scene, to, 1.5f );
		if ( EffectPlayer.Burst( scene, to, (from - to).Normal, RobotDress.ZapImpact ) is null )
			TyphonEffects.Build( end, BurstLook.Electric, 45 );
	}

	/// <summary>A bullet, from the barrel to what it hits.</summary>
	/// <param name="own">What shoots shows the flash of it.</param>
	public static void Tracer( Scene scene, Vector3 from, Vector3 to, Vector3 normal, bool own )
	{
		var go = Make( scene, from, 0.4f );
		go.AddComponent<RobotTracer>().Set( from, to );
		if ( !own )
			TyphonEffects.Emit( go, new TyphonEffects.Layer( TyphonEffects.Glow, Muzzle, 1 ) { Burst = 3, Rate = 0, Life = 0.06f, Size = 13, Radius = 1, Speed = 5, Additive = true } );
		if ( TyphonEffects.Light( go, Muzzle, 4, 150 ) is { } light )
			light.AddComponent<TyphonFlash>().Lasts = 0.07f;
		if ( normal.Length < 0.5f )
			return;
		var end = Make( scene, to + normal, 0.8f );
		TyphonEffects.Emit( end, new TyphonEffects.Layer( TyphonEffects.Spark, Muzzle, 1 ) { Burst = 6, Rate = 0, Life = 0.25f, Size = 2, Radius = 1, Speed = 130, Rise = -300, Additive = true } );
	}

	/// <summary>Particles that go the way an object faces.</summary>
	public static GameObject Jet( GameObject parent, TyphonEffects.Layer layer, float angle )
	{
		var go = TyphonEffects.Emit( parent, layer );
		if ( !go.IsValid() )
			return null;
		go.Enabled = false;
		go.GetComponent<ParticleSphereEmitter>( true )?.Destroy();
		var cone = go.AddComponent<ParticleConeEmitter>();
		cone.ConeAngle = angle;
		cone.ConeNear = layer.Radius;
		cone.ConeFar = layer.Radius * 2;
		cone.Rate = layer.Rate;
		cone.Burst = layer.Burst;
		cone.Loop = false;
		cone.Duration = layer.Duration;
		go.GetComponent<ParticleEffect>( true ).StartVelocity = new ParticleFloat( layer.Speed * 0.8f, layer.Speed );
		go.Enabled = true;
		return go;
	}
}

/// <summary>Lightning that jumps about for a moment.</summary>
public sealed class RobotBolt : Component
{
	const float Lasts = 0.3f;
	Vector3 from, to;
	TimeSince age;
	TimeUntil next;
	LineRenderer bright, wide;

	internal void Set( Vector3 from, Vector3 to )
	{
		(this.from, this.to) = (from, to);
		age = 0;
		bright = RobotEffects.Line( GameObject, new Color( 0.75f, 0.9f, 1 ), 3 );
		wide = RobotEffects.Line( GameObject, RobotEffects.Electric.WithAlpha( 0.8f ), 16 );
		if ( TyphonEffects.Light( GameObject, RobotEffects.Electric, 7, 380 ) is { } light )
			light.AddComponent<TyphonFlash>().Lasts = Lasts;
	}

	protected override void OnUpdate()
	{
		if ( age > Lasts )
		{
			bright?.DestroyGameObject();
			wide?.DestroyGameObject();
			Enabled = false;
			return;
		}
		if ( !next )
			return;
		next = 0.035f;
		float length = from.Distance( to );
		int count = Math.Clamp( (int)(length / 14), 3, 40 );
		var points = new Vector3[count + 1];
		for ( int i = 0; i <= count; i++ )
			points[i] = Vector3.Lerp( from, to, (float)i / count ) + (i == 0 || i == count ? 0 : Vector3.Random * MathF.Min( length * 0.05f, 9 ));
		RobotEffects.Draw( bright, points );
		RobotEffects.Draw( wide, points );
	}
}

/// <summary>A streak that goes by too fast to follow.</summary>
public sealed class RobotTracer : Component
{
	const float Speed = 320 * Space.Metre, Length = 3 * Space.Metre;
	Vector3 from, to;
	TimeSince age;
	LineRenderer line;

	internal void Set( Vector3 from, Vector3 to )
	{
		(this.from, this.to) = (from, to);
		age = 0;
		line = RobotEffects.Line( GameObject, RobotEffects.Muzzle, 2.4f );
	}

	protected override void OnUpdate()
	{
		float far = from.Distance( to ), head = age * Speed + Length * 0.5f;
		if ( head - Length > far || !line.IsValid() )
		{
			line?.DestroyGameObject();
			Enabled = false;
			return;
		}
		var way = (to - from).Normal;
		RobotEffects.Draw( line, from + way * MathF.Max( head - Length, 0 ), from + way * MathF.Min( head, far ) );
	}
}

/// <summary>How a robot looks beyond its model: its lens and light, what's broken off, sparks, and what it's firing. On every machine.</summary>
public sealed class RobotLooks : Component
{
	Robot robot;
	RobotStage stage = (RobotStage)(-1);
	RobotLens lens = (RobotLens)(-1);
	readonly List<int> lenses = new();
	SpotLight eye;
	GameObject smoke, sparks;
	TimeUntil nextSpark;

	// What it's firing
	string shown;
	bool firing;
	GameObject source, end;
	LineRenderer bright, wide;
	Vector3 at;

	internal static void Add( Robot robot )
	{
		if ( robot.GetComponent<RobotLooks>( true ) is null )
			OwnPart.AddTo<RobotLooks>( robot.GameObject );
	}

	protected override void OnStart()
	{
		robot = GetComponent<Robot>();
		// It may be gone again by now
		if ( !robot.IsValid() || robot.Renderer?.Model is not { } model )
		{
			Destroy();
			return;
		}
		var materials = model.Materials;
		for ( int i = 0; i < materials.Length; i++ )
		{
			if ( materials[i]?.Name is { } name && (name.Contains( "_lenscolor" ) || name.Contains( "_lightcolor" )) )
				lenses.Add( i );
		}
		if ( Application.IsDedicatedServer )
			return;
		var go = new GameObject( GameObject, true, "eye" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		eye = go.AddComponent<SpotLight>();
		eye.Shadows = false;
		eye.ConeOuter = 35;
		eye.ConeInner = 8;
		eye.Radius = 6 * Space.Metre;
		eye.LightColor = Color.Black;
	}

	static Color ColorOf( RobotLens lens ) => lens switch
	{
		RobotLens.Blue => new Color( 0.216f, 0.402f, 0.982f ), RobotLens.Green => new Color( 0.429f, 0.776f, 0.445f ), RobotLens.Red => new Color( 0.965f, 0.1f, 0.021f ),
		RobotLens.Orange => new Color( 0.965f, 0.4f, 0.05f ), _ => Color.Black,
	};

	/// <summary>Has it lose parts as it's damaged. They're all in its model, and only some of them seen.</summary>
	internal static void Wear( Robot robot, RobotStage stage )
	{
		int kit = stage switch { RobotStage.Whole => 0, RobotStage.Wrecked => 2, _ => 1 }, chassis = stage == RobotStage.Wrecked ? 1 : 0;
		if ( robot.Renderer.IsValid() && robot.Assets?.Showing( (Formats.CharacterFile.Kit, kit), (Formats.CharacterFile.Chassis, chassis) ) is { } mask )
			robot.Renderer.BodyGroups = mask;
	}

	void SetLens()
	{
		if ( PreyGameMount.Current is not { } host || !robot.Renderer.IsValid() )
			return;
		var material = Material.Load( host.MaterialUri( new MaterialKey( robot.Kind.LensOf( lens.ToString().ToLowerInvariant() ), 0 ) ) );
		foreach ( int index in lenses )
			robot.Renderer.Materials.SetOverride( index, material );
	}

	/// <summary>Its remains stay without a light.</summary>
	protected override void OnDisabled() => Clear();

	protected override void OnUpdate()
	{
		if ( !robot.IsValid() )
		{
			if ( kind is null )
			{
				Destroy();
				return;
			}
			// Only what's left of it is here
			lens = RobotLens.None;
			if ( kind is not null && PreyGameMount.Current is { } host && GetComponentInChildren<SkinnedModelRenderer>() is { } remains )
			{
				var off = Material.Load( host.MaterialUri( new MaterialKey( kind.LensOf( "none" ), 0 ) ) );
				foreach ( int index in lenses )
					remains.Materials.SetOverride( index, off );
			}
			Remains();
			Destroy();
			return;
		}
		kind = robot.Kind;
		if ( effects is null && robot.Effects.IsValid() )
			Dress();
		if ( robot.Stage != stage )
		{
			stage = robot.Stage;
			Wear( robot, stage );
			smoke?.Destroy();
			if ( effects.IsValid() )
			{
				if ( state is not null )
					effects.Shed( state );
				state = RobotDress.State( kind, stage );
				if ( state is not null )
					effects.Wear( state );
			}
			smoke = stage == RobotStage.Disabled && !effects.IsValid() ? Following( "smoke" ) : null;
			if ( smoke.IsValid() )
				TyphonEffects.Emit( smoke, new TyphonEffects.Layer( TyphonEffects.Smoke, new Color( 0.12f, 0.12f, 0.13f ), 0.45f ) { Rate = 9, Most = 24, Life = 1.6f, Size = 16, Radius = 6, Speed = 12, Rise = 50 } );
		}
		if ( robot.Lens != lens )
		{
			lens = robot.Lens;
			SetLens();
		}
		if ( Application.IsDedicatedServer )
			return;

		var middle = robot.Renderer.TryGetBoneTransform( "cog_jnt", out var cog ) ? cog.Position : robot.Middle;
		if ( smoke.IsValid() )
			smoke.WorldPosition = middle;
		if ( effects.IsValid() )
			UpdateEffects();
		else if ( (stage != RobotStage.Whole || robot.Stunned) && nextSpark )
		{
			nextSpark = robot.Stunned ? Game.Random.Float( 0.12f, 0.4f ) : stage == RobotStage.Disabled ? Game.Random.Float( 0.5f, 2 ) : Game.Random.Float( 2, 6 );
			Spark( middle + Vector3.Random * robot.Kind.Radius * 0.7f * Space.Metre );
		}

		if ( eye.IsValid() )
		{
			eye.WorldPosition = robot.BonePosition( turret ? "fx_light_jnt" : "fx_scan_jnt" ) + robot.Renderer.WorldRotation.Forward * 3;
			eye.WorldRotation = robot is RobotTurret { Open: true } gun ? Rotation.LookAt( Turned( gun ) ) : robot.Renderer.WorldRotation;
			// One that's hurt can't keep it steady
			float flicker = stage == RobotStage.Whole ? 1 : Game.Random.Float() < (stage == RobotStage.Damaged ? 0.04f : 0.2f) ? 0.15f : 1;
			eye.LightColor = Color.Lerp( eye.LightColor, ColorOf( lens ) * 2.2f * flicker, 0.4f );
		}
		UpdateFire();
	}

	EffectPlayer effects;
	string state;
	bool stunned;
	TimeUntil nextJet;

	void Dress()
	{
		effects = robot.Effects;
		if ( !turret )
			effects.Wear( RobotDress.Levitators );
		if ( RobotDress.Corrupted( robot ) )
			effects.Wear( RobotDress.Corrupt );
		var (on, last) = (kind, effects);
		effects.Leaving = () =>
		{
			if ( robot.Health <= 0 )
				last.Show( RobotDress.Destroyed( on ), 0, 3 );
		};
	}

	void UpdateEffects()
	{
		if ( robot.Stunned != stunned )
		{
			stunned = robot.Stunned;
			if ( stunned )
				effects.Wear( RobotDress.Stunned( kind ) );
			else
				effects.Shed( RobotDress.Stunned( kind ) );
		}

		// It lets off air on the side that it's leaving
		if ( turret || !nextJet || robot.Speed < 25 )
			return;
		float aside = robot.Velocity.Dot( robot.WorldRotation.Left );
		if ( MathF.Abs( aside ) < 45 )
			return;
		nextJet = Game.Random.Float( 0.5f, 1.2f );
		var side = aside > 0 ? "r" : "l";
		foreach ( var jet in new[] { "1_top", "2_top", "2_bottom", "5_bottom" } )
			effects.ShowAt( RobotDress.AirJet, $"{side}{jet}_airjet", 0, 0.25f );
	}

	RobotKind kind;
	bool turret => kind.IsTurret;

	static Vector3 Turned( RobotTurret gun ) => gun.WorldRotation * (Rotation.FromYaw( gun.Yaw ) * Rotation.FromPitch( -gun.Pitch )).Forward;

	void Spark( Vector3 where )
	{
		var go = new GameObject( GameObject, true, "spark" ) { WorldPosition = where };
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		TyphonEffects.Emit( go, new TyphonEffects.Layer( TyphonEffects.Spark, robot.Stunned ? RobotEffects.Electric : new Color( 1, 0.75f, 0.4f ), 1 ) { Burst = 14, Rate = 0, Life = 0.45f, Size = 2.2f, Radius = 2, Speed = 150, Rise = -350, Additive = true } );
		if ( TyphonEffects.Light( go, robot.Stunned ? RobotEffects.Electric : RobotEffects.Muzzle, 2, 120 ) is { } light )
			light.AddComponent<TyphonFlash>().Lasts = 0.15f;
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 1.2f;
	}

	/// <summary>What's left of it gives off smoke for a while.</summary>
	void Remains()
	{
		if ( effects.IsValid() )
			return;
		if ( Application.IsDedicatedServer || GetComponentInChildren<SkinnedModelRenderer>() is not { } remains )
			return;
		var go = new GameObject( remains.GameObject, true, "smoke" ) { WorldPosition = remains.TryGetBoneTransform( "cog_jnt", out var cog ) ? cog.Position : WorldPosition };
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		TyphonEffects.Emit( go, new TyphonEffects.Layer( TyphonEffects.Smoke, new Color( 0.08f, 0.08f, 0.09f ), 0.4f ) { Rate = 6, Most = 24, Life = 2.4f, Size = 20, Radius = 5, Speed = 10, Rise = 45, Duration = 12 } );
		go.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 16;
	}

	GameObject Following( string name )
	{
		if ( Application.IsDedicatedServer )
			return null;
		var go = new GameObject( GameObject, true, name ) { WorldPosition = robot.Middle };
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		return go;
	}

	// ---- What it's firing

	void Clear()
	{
		source?.Destroy();
		end?.Destroy();
		sparks?.Destroy();
		smoke?.Destroy();
		eye?.DestroyGameObject();
		source = end = null;
		bright = wide = null;
		shown = null;
	}

	void UpdateFire()
	{
		var move = robot.Shown?.Move;
		bool charging = move is { Kind: MoveKind.Beam or MoveKind.Zap or MoveKind.Ram };
		// A turret's bullets are shown one by one
		var now = turret || move is null || !robot.Firing && !charging ? null : move.Name;
		if ( now != shown || robot.Firing != firing )
		{
			source?.Destroy();
			end?.Destroy();
			source = end = null;
			bright = wide = null;
			(shown, firing) = (now, robot.Firing);
			at = robot.AimAt;
			if ( now is not null )
				Build( move );
		}
		if ( now is null || !source.IsValid() )
			return;

		at = at.Distance( robot.AimAt ) > 200 && !firing ? robot.AimAt : Vector3.Lerp( at, robot.AimAt, Math.Clamp( Time.Delta * 20, 0, 1 ) );
		var from = move.Kind == MoveKind.Scan ? robot.BonePosition( "fx_scan_jnt" ) : move.Kind == MoveKind.Ram ? robot.Middle : robot.BonePosition( move.Bone );
		source.WorldPosition = from;
		if ( (at - from).Length > 1 )
			source.WorldRotation = Rotation.LookAt( at - from );
		if ( end.IsValid() )
			end.WorldPosition = at;
		if ( move.Kind == MoveKind.Beam && firing )
		{
			float flicker = Game.Random.Float( 0.8f, 1.2f );
			bright.Width = 2.6f * flicker;
			wide.Width = 11 * flicker;
			RobotEffects.Draw( bright, from, at );
			RobotEffects.Draw( wide, from, at );
		}
		else if ( move.Kind == MoveKind.Scan )
		{
			// A fan, that goes up and down them
			var aside = source.WorldRotation.Left * 9;
			RobotEffects.Draw( bright, from, at + aside, at - aside, from );
			wide.Width = new Curve( new Curve.Frame( 0, 1 ), new Curve.Frame( 1, 30 ) );
			RobotEffects.Draw( wide, from, at );
		}
	}

	void Build( Move move )
	{
		source = Following( "fire" );
		if ( !source.IsValid() )
			return;
		int count = robot.ActionCount;
		bool on = firing;
		bool During() => robot.IsValid() && robot.ActionCount == count && firing == on && shown is not null;
		if ( effects.IsValid() )
		{
			switch ( move.Kind )
			{
				case MoveKind.Beam:
					effects.Show( firing ? "OperatorMilitary_Laser_MaintainFire_3P" : "OperatorMilitary_Laser_ChargeUp", 0, 6, During );
					if ( !firing )
						return;
					break;
				case MoveKind.Zap:
					effects.Show( firing ? "OperatorScience_ElectrodeFiring" : "OperatorScience_ElectrodeActive", 0, 3, During );
					TyphonEffects.Light( source, RobotEffects.Electric, 1.5f, 170 );
					return;
				case MoveKind.Flame when firing:
					effects.Show( "OperatorEngineer_Torch_Melee", 0, 5, During );
					break;
				case MoveKind.Ram:
					effects.ShowAt( RobotDress.Failing, "attach_fx", 0, 5, During );
					TyphonEffects.Light( source, new Color( 1, 0.35f, 0.1f ), firing ? 6 : 3, 260 );
					return;
			}
		}
		switch ( move.Kind )
		{
			case MoveKind.Beam when firing:
				bright = RobotEffects.Line( source, new Color( 1, 0.75f, 0.6f ), 2.6f );
				wide = RobotEffects.Line( source, RobotEffects.Laser, 11 );
				TyphonEffects.Light( source, RobotEffects.Laser, 3, 160 );
				end = Following( "burn" );
				if ( effects.IsValid() )
					EffectPlayer.At( Scene, new Transform( robot.AimAt, Rotation.LookAt( Vector3.Up ) ), end, 0, 1, RobotDress.LaserImpact );
				else
					TyphonEffects.Emit( end, new TyphonEffects.Layer( TyphonEffects.Spark, new Color( 1, 0.5f, 0.2f ), 1 ) { Rate = 70, Most = 60, Life = 0.35f, Size = 2, Radius = 1, Speed = 170, Rise = -300, Additive = true } );
				TyphonEffects.Emit( end, new TyphonEffects.Layer( TyphonEffects.Glow, RobotEffects.Laser, 0.9f ) { Rate = 30, Life = 0.1f, Size = 22, Radius = 1, Speed = 1, Along = 1, Additive = true } );
				TyphonEffects.Light( end, RobotEffects.Laser, 5, 200 );
				TyphonSpot.Put( end, "Play_Operator_Military_Laser_Sizzle_LP_01" );
				break;

			case MoveKind.Beam:
				TyphonEffects.Emit( source, new TyphonEffects.Layer( TyphonEffects.Glow, RobotEffects.Laser, 0.8f ) { Rate = 40, Life = 0.12f, Size = 14, Radius = 1, Speed = 1, Along = 1, Additive = true } );
				TyphonEffects.Light( source, RobotEffects.Laser, 2, 130 );
				break;

			case MoveKind.Zap:
				TyphonEffects.Emit( source, new TyphonEffects.Layer( TyphonEffects.Spark, RobotEffects.Electric, 1 ) { Rate = 45, Life = 0.2f, Size = 3, Radius = 4, Speed = 90, Along = 0.8f, Additive = true } );
				TyphonEffects.Emit( source, new TyphonEffects.Layer( TyphonEffects.Glow, RobotEffects.Electric, 0.5f ) { Rate = 24, Life = 0.12f, Size = 20, Radius = 2, Speed = 1, Along = 1, Additive = true } );
				TyphonEffects.Light( source, RobotEffects.Electric, 2.5f, 170 );
				break;

			case MoveKind.Flame when firing:
				float far = move.Far * Space.Metre;
				RobotEffects.Jet( source, new TyphonEffects.Layer( TyphonEffects.Flame, new Color( 1, 0.55f, 0.2f ), 1 ) { Rate = 150, Most = 140, Life = 0.45f, Size = 24, Radius = 1.5f, Speed = far * 2.6f, Rise = 40, Additive = true }, 7 );
				RobotEffects.Jet( source, new TyphonEffects.Layer( TyphonEffects.Glow, new Color( 0.35f, 0.55f, 1 ), 0.9f ) { Rate = 90, Most = 40, Life = 0.12f, Size = 9, Radius = 0.5f, Speed = far * 1.5f, Additive = true }, 2 );
				RobotEffects.Jet( source, new TyphonEffects.Layer( TyphonEffects.Ember, new Color( 1, 0.6f, 0.25f ), 1 ) { Rate = 25, Most = 40, Life = 0.7f, Size = 2, Radius = 2, Speed = far * 2.2f, Rise = 90, Additive = true }, 16 );
				TyphonEffects.Light( source, new Color( 1, 0.5f, 0.18f ), 5, 260 );
				break;

			case MoveKind.Scan:
				bright = RobotEffects.Line( source, RobotEffects.Scan.WithAlpha( 0.8f ), 1.4f );
				wide = RobotEffects.Line( source, RobotEffects.Scan.WithAlpha( 0.3f ), 12 );
				TyphonEffects.Light( source, RobotEffects.Scan, 1.2f, 140 );
				break;

			case MoveKind.Ram:
				TyphonEffects.Emit( source, new TyphonEffects.Layer( TyphonEffects.Spark, new Color( 1, 0.6f, 0.25f ), 1 ) { Rate = firing ? 120 : 40, Most = 120, Life = 0.4f, Size = 2.5f, Radius = 14, Speed = 130, Additive = true } );
				if ( firing )
					TyphonEffects.Emit( source, new TyphonEffects.Layer( TyphonEffects.Smoke, new Color( 0.15f, 0.13f, 0.12f ), 0.5f ) { Rate = 70, Most = 70, Life = 0.8f, Size = 18, Radius = 8, Speed = 10 } );
				TyphonEffects.Light( source, new Color( 1, 0.35f, 0.1f ), firing ? 6 : 3, 260 );
				break;
		}
	}
}
