using Sandbox;
using System;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal void BuildSewerWater( GameObject world )
	{
		var groups = ReadGroups();
		var human = groups.Find( g => g.Type == 0x48756d6e );
		Require( human.Count == 1 && human.Stride >= 432 );
		int p = Payload( human.Offset, 428 );
		Require( Big( p + 112 ) == 0x04000040 && BitConverter.Int32BitsToSingle( Big( p + 184 ) ) == 100 );
		// Swr? â†’ Swr! at 4A3973. DATA25 has nine responding Trop records.
		var troops = groups.Find( g => g.Type == 0x54726f70 );
		Require( troops.Count == 23 && troops.Stride == 288 );
		int replies = 0;
		for ( int i = 0; i < troops.Count; ++i )
			if ( (Big( objectOrigin + troops.Offset + i * troops.Stride + 112 ) & 15) == 1 ) ++replies;
		Require( replies == 9 );
		world.AddComponent<JetPickup>().IssueOnEntry = true;
		world.AddComponent<SewerWater>();
	}
}

internal struct SewerAir
{
	internal float Elapsed, Feedback, Phase;
	internal int Alpha, Seconds;
	internal bool Visible, Wet;

	// 4450E0, 445AD6. HUD runs before fog and before clearing AIR on a dry step.
	internal void Snapshot( double dt )
	{
		Phase = (float)(Phase + dt);
		if ( Phase > 1 ) Phase -= 1;
		Visible = Elapsed >= 15;
		Seconds = Math.Max( 0, (int)(45.5 - Elapsed) );
		Alpha = (int)((1.0 - Phase) * 510) & 255;
	}

	// 44C6A0. Compare before storing single precision. 4799BF rejects the
	// oxygen-warning call (zero sixth argument), leaving only HUD and damage.
	internal float Advance( bool wet, double dt, out bool hurt )
	{
		Wet = wet;
		hurt = false;
		double sum = wet ? Elapsed + dt : 0;
		Elapsed = (float)sum;
		if ( sum <= 45 ) return 0;
		double remaining = Feedback - dt;
		hurt = remaining < 0;
		Feedback = hurt ? 2 : (float)remaining;
		return (float)(4 * dt);
	}
}

public sealed class SewerWater : Component
{
	sealed class Diver
	{
		internal LevelData.FogView View;
		internal LevelData.FogCommand Command;
		internal int Region;
		internal float Height, Duck;
		internal SewerAir Air;
		internal Jetpack Pack;
		internal bool Seen;
		internal SoundHandle Loop;
		internal JetFlight Noise;
		internal JetFlight DamageRoll;
		internal float ScreamUntil;

		internal void Release()
		{
			if ( Pack.IsValid() && !Pack.IsProxy ) Pack.LeaveWaterScene();
			Pack = null;
			Loop?.Stop();
			Loop = null;
		}
	}

	readonly Dictionary<PlayerController,Diver> players = new();
	readonly List<PlayerController> removed = new();
	FootScene source;
	LevelData.FogMap profiles;
	BossHud.Glyph[] glyphs;
	SoundEvent splash, sewer, blocked, scream, death;
	readonly List<SoundHandle> sounds = new();
	Diver local;
	LevelData.SewerContacts contacts;
	SewerScripts scripts;
	SewerCreatures creatures;
	SewerSurface[] moving;
	Vector3[] prior, changes;

	void SnapshotSurfaces( LevelData.SewerContacts data )
	{
		if ( contacts != data )
		{
			contacts = data;
			scripts = GetComponent<SewerScripts>();
			creatures = GetComponent<SewerCreatures>();
			moving = new SewerSurface[data.Surfaces.Length];
			prior = new Vector3[moving.Length];
			changes = new Vector3[moving.Length];
			foreach ( var child in GameObject.Children )
			{
				if ( child.GetComponent<SewerSurface>() is not {} surface ) continue;
				for ( int i = 0; i < moving.Length; ++i )
					if ( data.Surfaces[i].Region == surface.Region )
					{
						moving[i] = surface;
						prior[i] = surface.LocalPosition;
					}
			}
		}
		for ( int i = 0; i < moving.Length; ++i )
		{
			if ( !moving[i].IsValid() || !data.Surfaces[i].Carrier ) continue;
			var position = moving[i].LocalPosition;
			changes[i] = position - prior[i];
			prior[i] = position;
		}
	}

	// 449209 compares last tick's height. 47C937 adds a displacement,
	// not velocity. Only the player owner moves, once per physics tick.
	void Carry( PlayerController player, Diver state, float height )
	{
		float previous = state.Height;
		state.Height = height;
		if ( player.IsProxy ) return;
		for ( int i = 0; i < moving.Length; ++i )
		{
			var spec = contacts.Surfaces[i];
			if ( !spec.Carrier || spec.Region != state.Region || !moving[i].IsValid() ) continue;
			var pose = moving[i].WorldTransform;
			var point = pose.PointToLocal( player.WorldPosition ) / PcMeshes.Scale;
			bool eligible = SewerPhysics.Carry( previous, point, spec.Triangles, out var support );
			if ( !float.IsFinite( support ) ) return;
			state.Height = support;
			if ( !eligible || changes[i] == Vector3.Zero ) return;
			var at = WorldTransform.PointToLocal( player.WorldPosition );
			player.WorldPosition = WorldTransform.PointToWorld( at + changes[i] );
			// Re-query the moving cap after the shift before recording height.
			point = pose.PointToLocal( player.WorldPosition ) / PcMeshes.Scale;
			SewerPhysics.Carry( previous, point, spec.Triangles, out state.Height );
			return;
		}
	}

	// 44AACB and 44AD6A. Probe the PC body center, not the camera.
	// Keep the two geometric solves local to the damage query. Applying
	// that push a second time to the physical pawn would duplicate collision.
	void Crush( PlayerController player, Diver state, float dt )
	{
		if ( !Networking.IsHost || !scripts.IsValid() || !creatures.IsValid() ) return;
		float offset = 4.3f - state.Duck * 10;
		state.Duck = Math.Clamp( state.Duck + (player.IsDucking ? dt : -dt), 0, .2f );
		if ( (uint)state.Region >= contacts.Rotors.Length ) return;
		var probe = player.WorldPosition + WorldRotation * Vector3.Up * (offset * PcMeshes.Scale);
		foreach ( int i in contacts.Rotors[state.Region] )
		{
			var spec = contacts.Surfaces[i];
			var surface = moving[i];
			if ( !surface.IsValid() ) continue;
			var pose = surface.WorldTransform;
			var p = pose.PointToLocal( probe ) / PcMeshes.Scale;
			if ( !SewerPhysics.Solve( spec.Triangles, ref p, 2 ) ) continue;
			if ( scripts.RotorActive( spec.Index ) )
			{
				float raw = SewerPhysics.Raw( SewerCreatures.Difficulty, dt, creatures.Roll() );
				Harm( player, surface.GameObject, raw, true );
				if ( !SewerScripts.Living( player ) ) return;
			}
			SewerPhysics.Solve( spec.Triangles, ref p, 2 );
			probe = pose.PointToWorld( p * PcMeshes.Scale );
		}
	}

	internal bool TryView( PlayerController player, out int region, out LevelData.FogCommand command )
	{
		players.TryGetValue( player, out var state );
		region = state?.Region ?? 0;
		command = state?.Command ?? default;
		return state != null;
	}

	internal bool Submerged( GameObject owner ) => owner.IsValid() &&
		owner.GetComponentInParent<PlayerController>() is {} player &&
		players.TryGetValue( player, out var state ) && state.Air.Wet;

	static SoundEvent Cue( string name )
	{
		var file = SoundFile.Load( $"mount://sote/sounds/{name}.vsnd" );
		return file == null || !file.IsValid ? null : new SoundEvent { Sounds = [file], UI = true };
	}

	// 49C10E â†’ 46F8FB..46F905. All of these clips are mono 11025 Hz.
	internal static float Rate( float pitch ) => (int)(11025.0 * pitch * 4) / 11025f;

	void Play( SoundEvent cue, int volume, float pitch )
	{
		if ( cue == null ) return;
		var handle = Sound.Play( cue );
		if ( handle == null ) return;
		handle.ListenLocal = true;
		handle.Volume = volume / 32700f;
		handle.Pitch = Rate( pitch );
		sounds.Add( handle );
	}

	static void Mix( Diver state, int volume, float pitch )
	{
		if ( state.Loop == null ) return;
		state.Loop.Volume = volume / 32700f;
		state.Loop.Pitch = Rate( pitch );
	}

	void Listen( Diver state, bool edge )
	{
		bool wet = state.Air.Wet;
		if ( edge ) Play( splash ??= Cue( "splash-3" ), 29000, ((wet ? .7f : 1) + .3f * state.Noise.Roll()) / 4 );
		if ( state.Loop?.IsPlaying != true && (sewer ??= Cue( "sewer2" )) != null )
		{
			state.Loop = Sound.Play( sewer );
			if ( state.Loop != null ) state.Loop.ListenLocal = true;
		}
		float r = state.Noise.Roll();
		Mix( state, wet ? 17000 : 12000, (wet ? .35f + .1f * r : .65f + .05f * r) / 4 );
	}

	internal void BlockedShot( GameObject owner )
	{
		if ( Networking.IsHost && Submerged( owner ) )
			Feedback( owner.GetComponentInParent<PlayerController>(), 14 );
	}

	internal void Swirl( PlayerController player )
	{
		if ( Networking.IsHost && player.IsValid() && Submerged( player.GameObject ) )
			Feedback( player, 59 );
	}

	// 4A23B6 Spik and 4A2EF3 Eatn share Humn 44D7D3. Only the eye
	// checks the victim's water bit before dispatch.
	internal void Spike( PlayerController player, GameObject attacker ) => Contact( player, attacker, 10 );
	internal void Eat( PlayerController player, GameObject attacker )
	{
		if ( player.IsValid() && Submerged( player.GameObject ) ) Contact( player, attacker, 100000 );
	}

	void Contact( PlayerController player, GameObject attacker, float raw )
	{
		if ( !Networking.IsHost || !player.IsValid() || !players.TryGetValue( player, out var state ) ) return;
		Harm( player, attacker, (float)(raw * (.7 + .3 * state.DamageRoll.Roll())), true );
	}

	// Direct Humn damage from 44D7D3 or 44C73F. Preserve the engine receiver's
	// protection and lethal rules without applying the enemy shot multiplier.
	void Harm( PlayerController player, GameObject attacker, float amount, bool hurt )
	{
		if ( player.GetComponentInParent<IDamageable>() is not { Health: > 0 } victim ) return;
		float before = victim.Health;
		var point = player.WorldPosition;
		var hit = new DamageInfo( amount, attacker, null ) { Origin = attacker.IsValid() ? attacker.WorldPosition : point, Position = point };
		victim.OnDamage( hit );
		if ( !player.IsValid() || victim.Health >= before ) return;
		if ( victim.Health < 1 ) Feedback( player, 21 );
		if ( hurt ) Feedback( player, 48 );
	}

	void Feedback( PlayerController player, int sample )
	{
		if ( !Networking.IsHost || !player.IsValid() ) return;
		if ( !player.IsProxy ) { PlayFeedback( player, sample ); return; }
		var owner = GetComponent<SewerScripts>();
		if ( owner.IsValid() && owner.Presentation.IsValid() ) owner.Presentation.WaterCue( player.Id, sample );
	}

	internal void PlayFeedback( PlayerController player, int sample )
	{
		if ( !player.IsValid() || player.IsProxy || !players.TryGetValue( player, out var state ) ) return;
		switch ( sample )
		{
			case 59: Mix( state, 26000, .1375f ); break;
			case 14: Play( blocked ??= Cue( "creatlrk" ), 32700, (.4f + .4f * state.Noise.Roll()) / 4 ); break;
			case 21: Play( death ??= Cue( "death2" ), 25000, .25f ); break;
			case 48:
				if ( Time.Now < state.ScreamUntil ) break;
				for ( int i = 0; i < 2; i++ )
					Play( scream ??= Cue( "trprscrm4" ), 32700, (1.15f - .3f * state.Noise.Roll()) / 4 );
				state.ScreamUntil = Time.Now + .5f + .2f * state.Noise.Roll();
				break;
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( Scene.IsEditor ) return;
		if ( source?.Profiles == null )
		{
			Release();
			var path = GetComponent<EchoView>()?.SourcePath;
			if ( string.IsNullOrEmpty( path ) ) return;
			source = Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( path ) as FootScene;
			if ( source?.Profiles == null ) return;
			profiles = source.Profiles;
		}
		if ( profiles != source.Profiles || FootLevel.Controls is not {} bank ) { Release(); return; }
		SnapshotSurfaces( bank.Contacts );
		for ( int i = sounds.Count - 1; i >= 0; --i )
			if ( !sounds[i].IsPlaying ) sounds.RemoveAt( i );
		local = null;
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( !player.Active || (player.IsProxy && !Networking.IsHost) ||
				player.GetComponentInParent<IDamageable>() is not { Health: > 0 } ) continue;
			if ( !players.TryGetValue( player, out var state ) )
			{
				state = new Diver { Region = source.Start.Region, View = profiles.NewView() };
				players.Add( player, state );
			}
			state.Seen = true;
			Step( player, state );
		}
		foreach ( var pair in players )
		{
			if ( !pair.Value.Seen ) { pair.Value.Release(); removed.Add( pair.Key ); }
			pair.Value.Seen = false;
		}
		foreach ( var stale in removed ) players.Remove( stale );
		removed.Clear();
	}

	void Step( PlayerController player, Diver state )
	{
		const float unit = PcMeshes.Scale;
		var dt = Time.Delta;
		state.Air.Snapshot( dt );
		var ground = player.GroundObject;
		float height = ground.IsValid() ? 0 : float.PositiveInfinity;
		if ( !ground.IsValid() && player.WorldPosition.z > -200 * unit )
		{
			var start = player.WorldPosition;
			var trace = Scene.Trace.Ray( start, start.WithZ( -200 * unit ) )
				.IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" ).Run();
			if ( trace.Hit )
			{
				ground = trace.GameObject;
				height = (start.z - trace.EndPosition.z) / unit;
			}
		}
		if ( ground.IsValid() && ground.GetComponent<EchoFloor>() is {} floor ) state.Region = floor.Region;
		Carry( player, state, height );
		Crush( player, state, dt );
		if ( !SewerScripts.Living( player ) ) return;
		state.Command = state.View.Advance( state.Region, player.EyePosition.z / unit, dt );
		bool edge = state.View.Submerged != state.Air.Wet;
		float raw = state.Air.Advance( state.View.Submerged, dt, out bool hurt );
		if ( !player.IsProxy )
		{
			local = state;
			Listen( state, edge );
			if ( !state.Pack.IsValid() || state.Pack.Wearer != player )
			{
				state.Pack = null;
				foreach ( var pack in Scene.GetAllComponents<Jetpack>() )
					if ( pack.Wearer == player && !pack.IsProxy ) { state.Pack = pack; break; }
			}
			if ( state.Pack.IsValid() )
			{
				state.Pack.InWater = state.Air.Wet;
				state.Pack.WaterPhase = state.Air.Phase;
			}
		}
		if ( Networking.IsHost && raw > 0 ) Harm( player, null, raw, hurt );
	}

	protected override void OnPreRender()
	{
		if ( local == null || !local.Air.Visible || !Scene.Camera.IsValid() ||
			ConsoleSystem.GetValue( "sandbox.hud_draw", "True" ) == "False" ) return;
		if ( glyphs == null )
		{
			if ( Sandbox.Mounting.Directory.Get( "sote" ) is not GameMount mount ) return;
			using var exe = mount.OpenData( "Shadows.exe" );
			glyphs = BossHud.ReadFonts( exe, "AIR 0123456789", 0 );
		}
		using var painter = Scene.Camera.BeginHud();
		float scale = painter.Bounds.Height / 240f, x = 28 * scale;
		var tint = new Color( 0, 0, 1, local.Air.Alpha / 255f );
		int n = local.Air.Seconds;
		for ( int i = 0; i < 6; ++i )
		{
			if ( i == 4 && n < 10 ) continue;
			var g = glyphs[i < 4 ? i : 4 + (i == 4 ? n / 10 : n % 10)];
			if ( g.Image != null )
				painter.Texture( g.Image, new Rect( x + g.X * scale, (172 + g.Y) * scale, g.Image.Width * scale, g.Image.Height * scale ), tint );
			x += g.Advance * scale;
		}
	}

	void Release()
	{
		foreach ( var state in players.Values ) state.Release();
		players.Clear();
		foreach ( var handle in sounds ) handle.Stop();
		sounds.Clear();
		sewer = splash = blocked = death = scream = null;
		local = null;
		glyphs = null;
		contacts = null;
		moving = null;
		prior = changes = null;
		scripts = null;
		creatures = null;
		profiles = null;
		source = null;
	}

	protected override void OnDisabled() => Release();
}
