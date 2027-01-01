using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Prey;

/// <summary>
/// Typhon don't quite hold together. Every few seconds, and whenever they do something sudden, they jump about in place, leave
/// smears and copies of themselves behind, and are whole again a moment later. Ink and strands come off them all the time.
/// Every machine shows that by itself.
/// </summary>
public sealed class TyphonGlitch : Component
{
	/// <summary>Further away than this it isn't worth showing.</summary>
	const float Seen = 45 * Space.Metre;

	/// <summary>A Mimic's body is the same from four sides. Rather than turn further than this, it's suddenly the other way around.</summary>
	const float MostTurned = 25;

	const int Copies = 2, Torn = 5, Smears = 3;

	Typhon npc;
	GameObject body, trails;
	Transform rest;
	float size, facing, strength;
	bool mimic, splits, near, whole = true, dying, ended;
	TimeUntil until, step, next, turnAgain, lookAgain;
	readonly List<(string Bone, GameObject Source)> strands = new();
	readonly List<SkinnedModelRenderer> copies = new();
	readonly List<SpriteRenderer> smears = new();

	/// <summary>Where its body would be, if it kept together.</summary>
	internal Transform? Settled { get; private set; }

	internal static void Add( Typhon npc )
	{
		if ( Application.IsDedicatedServer || npc.Kind.Gait == Gait.Still || npc.Kind.Suicidal || npc.GetComponent<TyphonGlitch>( true ) is not null )
			return;
		OwnPart.AddTo<TyphonGlitch>( npc.GameObject );
	}

	/// <summary>Has it come apart for a moment.</summary>
	/// <param name="hard">How badly, about 1.</param>
	internal static void Shake( Typhon npc, float hard, float lasts )
	{
		if ( npc.GetComponent<TyphonGlitch>() is { } glitch )
			glitch.Begin( hard, lasts );
	}

	/// <summary>Its body is about to fall, and stays. Nothing of this is to be left on it.</summary>
	internal static void End( Typhon npc ) => npc.GetComponent<TyphonGlitch>( true )?.End();

	void End()
	{
		if ( ended )
			return;
		TakeAway();
		ended = true;
		Destroy();
	}

	protected override void OnStart()
	{
		npc = GetComponent<Typhon>();
		if ( !npc.IsValid() || !npc.Ready || !npc.Renderer.IsValid() )
			return;
		body = npc.Renderer.GameObject;
		rest = body.LocalTransform;
		mimic = npc.Kind.Mimics;
		size = npc.Kind.Height * Space.Metre;
		facing = npc.WorldRotation.Yaw();
		next = Game.Random.Float( 1, 5 );
		if ( PreyGameMount.Current is { } host )
			_ = TyphonPictures.Load( host );
	}

	void Begin( float hard, float lasts )
	{
		if ( !near || npc.Disguise is not null || npc.Veiled || npc.Dying && dying )
			return;
		strength = until ? hard : MathF.Max( strength, hard );
		until = MathF.Max( until ? 0 : until.Relative, lasts );
		step = 0;
		whole = false;
	}

	protected override void OnUpdate()
	{
		if ( ended )
			return;
		// It's a body now, or one that somebody else's machine made
		if ( npc is not null && !npc.IsValid() || Tags.Has( "ragdoll" ) )
		{
			End();
			return;
		}
		if ( !body.IsValid() || !npc.IsValid() )
			return;

		if ( lookAgain )
		{
			lookAgain = 0.4f;
			near = Scene.Camera is { } camera && camera.IsValid() && camera.WorldPosition.Distance( npc.WorldPosition ) < Seen;
			Trail( near && npc.Disguise is null && !npc.Veiled && !npc.Dying );
		}
		foreach ( var (bone, source) in strands )
		{
			if ( source.IsValid() )
				source.WorldPosition = bone is null ? npc.Middle : npc.BonePosition( bone );
		}

		if ( npc.Dying && !dying )
		{
			Begin( 1.6f, 0.45f );
			dying = true;
		}
		if ( next )
		{
			next = Game.Random.Float( 2, 5 );
			if ( near && !npc.Dying && npc.Disguise is null )
			{
				Begin( mimic ? 1 : 0.7f, Game.Random.Float( 0.15f, 0.4f ) );
				if ( mimic )
				{
					npc.GetComponent<TyphonSounds>()?.Say( "Play_Mimic_Glitch" );
					npc.Effects?.Show( "Mimic_Glitch", 0, 0.5f );
				}
			}
		}

		// One that's about to be several doesn't hold together at all, and less and less so
		splits = mimic && npc.Shown?.Move is { } move && TyphonDress.Splits( move );
		if ( splits )
		{
			float left = npc.Shown.LastBegins + npc.Shown.Move.Hits[^1] - npc.Shown.Age;
			if ( left > -0.25f )
				Begin( left > 0 ? MathX.Lerp( 1.7f, 0.8f, Math.Clamp( left / 3.5f, 0, 1 ) ) : 0.9f, 0.05f );
		}
		else if ( mimic && npc.Shown?.Move is { Kind: MoveKind.Feed } && next.Relative > 1 )
			next = Game.Random.Float( 0.4f, 1 );

		float turned = mimic ? Turn() : 0;
		Settled = rest.WithRotation( Rotation.FromYaw( turned ) );
		if ( until || npc.Disguise is not null || npc.Veiled )
		{
			if ( !whole )
				Mend();
			body.LocalTransform = Settled.Value;
			return;
		}
		if ( !step )
			return;
		step = Game.Random.Float( 0.03f, 0.075f );
		Jump( turned );
	}

	/// <summary>How far its body lags behind the way that it's going, in degrees.</summary>
	float Turn()
	{
		float to = npc.WorldRotation.Yaw(), apart = Between( to, facing );
		if ( MathF.Abs( apart ) > MostTurned )
		{
			facing = to;
			if ( turnAgain && near )
			{
				turnAgain = 0.35f;
				Begin( 0.75f, Game.Random.Float( 0.08f, 0.16f ) );
			}
			return 0;
		}
		float eased = apart * MathF.Exp( -Time.Delta * 7 );
		facing = to - eased;
		return -eased;
	}

	static float Between( float to, float from )
	{
		float apart = (to - from) % 360;
		return apart > 180 ? apart - 360 : apart < -180 ? apart + 360 : apart;
	}

	/// <summary>It's somewhere else for a few frames, out of shape, and so is what it leaves behind.</summary>
	void Jump( float turned )
	{
		float hard = strength * (0.5f + 0.5f * Game.Random.Float());
		var random = Game.Random;
		if ( random.Float() < 0.75f )
		{
			float aside = size * (mimic ? 0.22f : 0.05f) * hard;
			var moved = new Vector3( random.Float( -aside, aside ), random.Float( -aside, aside ), random.Float( 0, aside * 0.4f ) );
			float yaw = turned + (mimic ? random.Int( 0, 3 ) * 90 + random.Float( -12, 12 ) : random.Float( -9, 9 ) * hard);
			float taller = 1 + random.Float( -0.16f, 0.24f ) * hard, wider = 1 + random.Float( -0.2f, 0.26f ) * hard;
			body.LocalTransform = new Transform( rest.Position + moved, Rotation.FromYaw( yaw ), new Vector3( wider, wider, taller ) );
		}
		else
			body.LocalTransform = rest.WithRotation( Rotation.FromYaw( turned ) );

		for ( int i = 0; i < Torn; i++ )
		{
			if ( splits || i < copies.Count )
				Copy( i, (splits || i < Copies) && random.Float() < 0.5f * strength, hard );
			else if ( i < Copies )
				Copy( i, random.Float() < 0.5f * strength, hard );
		}
		for ( int i = 0; i < Smears; i++ )
			Smear( i, random.Float() < 0.65f, hard );
	}

	/// <summary>One more of it, beside it and as it stood just now.</summary>
	void Copy( int which, bool shown, float hard )
	{
		if ( which >= copies.Count )
		{
			if ( !shown )
				return;
			var go = new GameObject( npc.GameObject, true, "copy" );
			// Bones are counted from where the model is. With that at the origin they're in the world, and stay there as it moves on
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
			go.WorldTransform = global::Transform.Zero;
			var made = go.AddComponent<SkinnedModelRenderer>();
			made.Model = npc.Renderer.Model;
			made.UseAnimGraph = false;
			made.RenderType = ModelRenderer.ShadowRenderType.Off;
			made.Tint = npc.Renderer.Tint;
			copies.Add( made );
			// It has nothing to show yet
			made.Enabled = false;
			return;
		}

		var copy = copies[which];
		if ( !copy.IsValid() )
			return;
		copy.Enabled = shown;
		if ( !shown )
			return;

		float far = size * (mimic ? 0.6f : 0.16f) * hard;
		var middle = npc.Middle;
		var aside = Rotation.FromYaw( Game.Random.Float( 360 ) ).Forward * Game.Random.Float( far * 0.4f, far );
		var turn = Rotation.FromYaw( mimic ? Game.Random.Float( -40, 40 ) : Game.Random.Float( -10, 10 ) );
		float larger = Game.Random.Float( 0.92f, mimic ? 1.4f : 1.12f );
		copy.WorldTransform = global::Transform.Zero;
		var pose = npc.Renderer.GetBoneTransforms( true );
		var all = npc.Renderer.Model.Bones.AllBones;
		for ( int i = 0; i < pose.Length && i < all.Count; i++ )
			copy.SetBoneTransform( all[i], new Transform( middle + aside + turn * (pose[i].Position - middle) * larger, turn * pose[i].Rotation, pose[i].Scale * larger ) );
	}

	void Smear( int which, bool shown, float hard )
	{
		if ( which >= smears.Count )
		{
			var go = new GameObject( npc.GameObject, true, "smear" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			var made = go.AddComponent<SpriteRenderer>();
			made.Lighting = false;
			made.Shadows = false;
			made.DepthFeather = 6;
			smears.Add( made );
		}

		var smear = smears[which];
		var pictures = TyphonPictures.Of( mimic ? TyphonPictures.Smear : TyphonPictures.Tear );
		if ( !smear.IsValid() )
			return;
		smear.Enabled = shown && pictures.Length > 0;
		if ( !smear.Enabled )
			return;

		var random = Game.Random;
		smear.Sprite = Sprite.FromTexture( random.FromArray( pictures ) );
		float wide = mimic ? size * 1.5f : MathF.Min( size * 0.42f, 90 );
		smear.Size = mimic ? new Vector2( wide * random.Float( 0.9f, 1.7f ), wide * random.Float( 0.5f, 1.25f ) ) : new Vector2( wide * random.Float( 0.8f, 1.3f ), wide * random.Float( 1.4f, 2.4f ) );
		smear.Color = new Color( 0.012f, 0.012f, 0.018f, random.Float( 0.35f, 1 ) );
		smear.FlipHorizontal = random.Float() < 0.5f;
		float around = size * (mimic ? 0.5f : 0.22f);
		smear.WorldPosition = npc.Middle + new Vector3( random.Float( -around, around ), random.Float( -around, around ), random.Float( -0.25f, 0.3f ) * size );
	}

	/// <summary>It's whole again.</summary>
	void Mend()
	{
		whole = true;
		foreach ( var copy in copies )
		{
			if ( copy.IsValid() )
				copy.Enabled = false;
		}
		foreach ( var smear in smears )
		{
			if ( smear.IsValid() )
				smear.Enabled = false;
		}
	}

	/// <summary>Ink that comes off it, or strands that blow about its limbs.</summary>
	void Trail( bool on )
	{
		if ( trails.IsValid() )
		{
			if ( trails.Enabled != on )
				trails.Enabled = on;
			return;
		}
		// The game's own are better
		if ( !on || npc.Effects.IsValid() || TyphonPictures.Film( TyphonPictures.Wind ) is null )
			return;

		trails = new GameObject( npc.GameObject, true, "trails" );
		trails.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var ink = new Color( 0.012f, 0.012f, 0.018f );
		if ( mimic )
		{
			var go = new GameObject( trails, true, "ink" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			TyphonEffects.Emit( go, new TyphonEffects.Layer( TyphonEffects.Smoke, ink, 0.55f ) { Rate = 7, Most = 12, Life = 0.7f, Size = size * 0.45f, Radius = size * 0.25f, Speed = 8, Along = 0.35f } );
			strands.Add( (null, go) );
			return;
		}

		var there = npc.Assets.Model.Bones.AllBones.Select( x => x.Name ).ToArray();
		float wide = MathF.Min( size * 0.17f, 46 );
		foreach ( var wanted in new[] { "head_jnt", "spine1_jnt", "spine3_jnt", "l_upperArm_jnt", "r_upperArm_jnt", "l_lowerArm_jnt", "r_lowerArm_jnt", "l_lowerLeg_jnt", "r_lowerLeg_jnt" } )
		{
			if ( there.FirstOrDefault( x => x.Equals( wanted, StringComparison.OrdinalIgnoreCase ) ) is not { } bone )
				continue;
			var go = new GameObject( trails, true, bone );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			TyphonEffects.Emit( go, new TyphonEffects.Layer( null, ink, 0.8f ) { Film = TyphonPictures.Wind, Rate = 9, Most = 8, Life = 0.42f, Size = wide, Radius = wide * 0.25f, Speed = 10, Rise = 60, Along = 0.45f, Lean = 25 } );
			strands.Add( (bone, go) );
		}
	}

	protected override void OnDisabled()
	{
		if ( !ended )
			TakeAway();
	}

	void TakeAway()
	{
		if ( body.IsValid() )
			body.LocalTransform = rest;
		Mend();
		foreach ( var copy in copies.Where( x => x.IsValid() ) )
			copy.DestroyGameObject();
		foreach ( var smear in smears.Where( x => x.IsValid() ) )
			smear.DestroyGameObject();
		copies.Clear();
		smears.Clear();
		strands.Clear();
		if ( trails.IsValid() )
			trails.Destroy();
	}
}
