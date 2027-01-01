using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Sandbox.Npcs;

namespace Prey;

/// <summary>What a player playing as a Typhon has it do. The host reads what they press, and does it.</summary>
public sealed partial class Typhon : Component.IPressable
{
	/// <summary>How much of a move's usual rest a player waits before doing it again.</summary>
	const float PilotRest = 0.6f;

	/// <summary>A player can play as this one, and it does nothing by itself.</summary>
	[Property, Sync( SyncFlags.FromHost )] public bool Playable { get; set; }

	[Sync( SyncFlags.FromHost )] bool InAir { get; set; }

	internal TyphonSeat Chair => seat.IsValid() ? seat : seat = Playable ? GetComponentInChildren<TyphonSeat>( true ) : null;
	internal PlayerController Pilot => Chair?.GetOccupant();

	/// <summary>Off its feet.</summary>
	bool Airborne => Playable ? InAir : IsAirborne && !pinned;

	/// <summary>The same, on every machine.</summary>
	internal bool Aloft => Networking.IsHost ? Airborne : InAir;

	/// <summary>It has been thrown off its feet, and lies about limp. To the engine that's in the air, too.</summary>
	internal bool Limp => Aloft && Renderer.IsValid() && Renderer.GetComponent<ModelPhysics>() is { Enabled: true };

	/// <summary>What its player looks at. Host only.</summary>
	Vector3 Aim { get; set; }

	TyphonSeat seat;
	Vector3 drift;
	int turnToStrike;
	bool wasRidden, lies;
	readonly HashSet<string> downs = new();

	/// <summary>Does what its player asks for. Host only.</summary>
	void Steer( float delta )
	{
		if ( dying )
			return;
		if ( Of is not null )
			TakeIn();

		// It doesn't finish a swing at whoever just got out of it
		bool ridden = Pilot is not null;
		// It doesn't do as they say any more once they're on their way out
		if ( ridden && Changed && TyphonReturn.IsReturning( this ) )
		{
			wasRidden = true;
			if ( Action is not null )
				Do( null );
			if ( Kind.Gait == Gait.Ground )
				Walk( Vector3.Zero, 0, delta );
			else if ( Kind.Gait == Gait.Hover )
				Fly( Vector3.Zero, delta );
			return;
		}
		if ( wasRidden && !ridden )
		{
			if ( Changed )
			{
				ChangeBack();
				return;
			}
			if ( Action is not null )
				Do( null );
		}
		wasRidden = ridden;

		var wish = Vector3.Zero;
		float speed = 0;
		if ( Pilot is { } pilot && (pilot.Network.Owner ?? Connection.Local) is { } player )
		{
			var eyes = pilot.EyeAngles;
			Aim = LookedAt( eyes );

			var ahead = Kind.Gait == Gait.Hover ? eyes.ToRotation() : Rotation.FromYaw( eyes.yaw );
			float forward = (player.Down( "Forward" ) ? 1 : 0) - (player.Down( "Backward" ) ? 1 : 0);
			float left = (player.Down( "Left" ) ? 1 : 0) - (player.Down( "Right" ) ? 1 : 0);
			wish = ahead.Forward * forward + ahead.Left * left;
			if ( Kind.Gait == Gait.Hover )
				wish += Vector3.Up * ((player.Down( "Jump" ) ? 1 : 0) - (player.Down( "Duck" ) ? 1 : 0));
			wish = wish.ClampLength( 1 );
			speed = (player.Down( "Run" ) ? Kind.PlaySprint : player.Down( "Walk" ) ? Kind.WalkSpeed : Kind.PlayRun) * Space.Metre;

			ReadButtons( player, wish );
			if ( !IsValid || dying )
				return;
			if ( Action is null && Kind.Gait == Gait.Hover )
				TurnTo( Aim, delta );
		}

		switch ( Kind.Gait )
		{
			case Gait.Ground when current?.Kind != MoveKind.Wall:
				Walk( wish, speed, delta );
				break;
			case Gait.Hover:
				Fly( wish * speed, delta );
				break;
		}
	}

	void ReadButtons( Connection player, Vector3 wish )
	{
		bool jump = Pressed( player, "Jump" ), low = Pressed( player, "Duck" ), hide = Pressed( player, "Reload" ), taunt = Pressed( player, "Slot1" );
		if ( current?.Kind == MoveKind.Wall )
		{
			if ( IsOnWall && !current.Name.StartsWith( "off_" ) )
				HoldOn( player, jump, low );
			return;
		}
		if ( Kind.Gait == Gait.Ground && Kind.Jump > 0 && jump && !Airborne && (Action is null || CanCutShort( 0.3f )) )
		{
			if ( Kind.Mimics && wish.Length > 0.3f && WallAimedAt() is { } onto )
			{
				Reveal();
				Do( onto );
				return;
			}
			Do( null );
			float gravity = MathF.Max( -Scene.PhysicsWorld.Gravity.z, 100 );
			Throw( drift.WithZ( MathF.Sqrt( 2 * gravity * Kind.Jump * Space.Metre ) ) );
			return;
		}

		if ( Kind.Mimics && jump && Airborne && Action is null && CatchWall() )
			return;

		if ( Kind.Mimics && hide && !Airborne && (Action is null || CanCutShort( 0.25f )) )
		{
			if ( Action is not null )
				Do( null );
			if ( Disguise is null )
				Hide();
			else
				Reveal();
			return;
		}
		if ( Kind.Unseen && hide )
			wishesToBeSeen = !wishesToBeSeen;
		if ( Kind.Shield && hide )
			Alarm( AimedAt( Pilot.EyeAngles.ToRotation().Forward, 60 ) );

		// It stays down until it's told otherwise, or goes somewhere
		if ( Kind.Lurks && Pressed( player, "Slot2" ) && !Airborne && (lies || Action is null || CanCutShort( 0.25f )) )
		{
			lies = !lies;
			Do( Kind.Find( lies ? "lurk_a" : "lurk_out" ) );
			return;
		}
		if ( lies && wish.Length > 0.5f )
		{
			lies = false;
			if ( Crouches )
				Do( null );
		}
		else if ( lies && Action is null )
			Do( Kind.Find( Game.Random.Float() < 0.5f ? "lurk_a" : "lurk_b" ) );

		foreach ( var control in Kind.Controls )
		{
			if ( player.Down( control.Button ) && Use( control, player ) )
				return;
		}

		if ( taunt && Action is null && !Airborne && Kind.Rig.Notice is { } notice )
			Do( notice );
		// It doesn't have to see a strike through to its end, once it has struck
		else if ( Action is not null && wish.Length > 0.5f && CanCutShort( 0.45f ) )
			Do( null );
	}

	/// <summary>Whether it's down only now.</summary>
	bool Pressed( Connection player, string button )
	{
		if ( player.Down( button ) )
			return downs.Add( button );
		downs.Remove( button );
		return false;
	}

	bool CanCutShort( float after )
		=> current is { Kind: MoveKind.Strike or MoveKind.Shift, Hits.Length: > 0 } move && hitsDone >= move.Hits.Length && animator.Age > animator.LastBegins + move.Hits[^1] + after;

	/// <summary>Does what a button is for, if it can now.</summary>
	bool Use( Control control, Connection player )
	{
		if ( Airborne || Action is not null && !CanCutShort( 0.25f ) && !Crouches )
			return false;

		// Some it has one for when it stands, and one for when it's bent low
		var moves = control.Moves.Select( Kind.Find ).Where( Stands ).ToArray();
		if ( moves.Length == 0 || !moves.Any( Rested ) || !moves.All( CanNow ) )
			return false;

		Reveal();
		var target = AimedAt( Pilot.EyeAngles.ToRotation().Forward, moves.Max( x => x.Far ) * 1.2f );
		// So that what it has let loose, or holds in the air, goes for the same one
		if ( target.IsValid() && IsSomeone( target ) )
			Send( target );
		bool lay = Crouches;
		lies = false;
		Move move;
		switch ( moves[0].Kind )
		{
			case MoveKind.Aside:
				// Whichever way they're going. Ahead or back is further, for those that can be gone in between
				if ( Kind.Find( "vanish_ahead" ) is not null && moves.All( Rested ) && player.Down( "Forward" ) != player.Down( "Backward" ) && !player.Down( "Left" ) && !player.Down( "Right" ) )
					return Dash( Rotation.FromYaw( Pilot.EyeAngles.yaw ).Forward * (player.Down( "Forward" ) ? 1 : -1), moves );
				bool right = player.Down( "Right" ) || !player.Down( "Left" ) && Game.Random.Float() < 0.5f;
				// It goes to its own side, which isn't always theirs
				WorldRotation = Rotation.FromYaw( Pilot.EyeAngles.yaw );
				return moves.All( Rested ) && Do( moves[right ? 1 : 0] );

			case MoveKind.Raise:
				target = BodyNear( Aim, 4 * Space.Metre ) ?? BodyNear( WorldPosition, 12 * Space.Metre );
				return target.IsValid() && DistanceTo( target ) < 15 && Do( moves[0], target );

			case MoveKind.Control:
				return CanTake( target ) && Do( moves[0], target );

			case MoveKind.Feed:
				target = BodyNear( Aim, 3 * Space.Metre ) ?? BodyNear( WorldPosition, 4 * Space.Metre );
				return target.IsValid() && DistanceTo( target ) < 4 && Mimics( Scene ) < MostMimics && Do( moves[0], target );

			case MoveKind.Strike when lay && Kind.Find( "lurk_strike" ) is { } out_:
				return Do( out_, target );

			// Someone beside it, or behind
			case MoveKind.Strike when moves[0].Near < 2 && !Crouched && target.IsValid() && DistanceTo( target ) < 6:
				float aside = Angles.NormalizeAngle( Rotation.LookAt( (target.WorldPosition - WorldPosition).WithZ( 0 ) ).Yaw() - WorldRotation.Yaw() );
				if ( MathF.Abs( aside ) > 60 && Kind.Find( aside > 0 ? "side_left" : "side_right" ) is { } turned )
					return Do( turned, target );
				break;
		}
		if ( moves.All( x => x.Near < 2 ) )
			// One claw after the other
			move = moves[turnToStrike++ % moves.Length];
		else
		{
			float far = target.IsValid() ? DistanceTo( target ) : (Aim - WorldPosition).WithZ( 0 ).Length / Space.Metre;
			move = moves.FirstOrDefault( x => far <= x.Far ) ?? moves[^1];
		}
		return Rested( move ) && Do( move, target );
	}

	/// <summary>Is gone, and some way further on a moment later.</summary>
	bool Dash( Vector3 way, Move[] rests )
	{
		var trace = Scene.Trace.Sphere( Kind.Radius * 0.8f * Space.Metre, Middle, Middle + way * 9 * Space.Metre ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( alive ).Run();
		float far = trace.StartedSolid ? 0 : trace.Distance - 8;
		if ( far < 2 * Space.Metre )
			return false;
		foreach ( var move in rests )
			rested[move.Name] = Time.Now + 2.5f;
		return ShiftTo( WorldPosition + way * far );
	}

	/// <summary>What's in the middle of the player's screen.</summary>
	Vector3 LookedAt( Angles eyes )
	{
		var from = Chair.WorldPosition + Vector3.Up * TyphonSeat.ViewHeight;
		var way = eyes.ToRotation().Forward;
		var trace = Scene.Trace.Ray( from, from + way * 6000 ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" ).Run();
		return trace.Hit ? trace.HitPosition : from + way * 6000;
	}

	/// <summary>Whom a player means: the one nearest the middle of their screen, within reach.</summary>
	GameObject AimedAt( Vector3 way, float reach )
	{
		var from = Chair.WorldPosition + Vector3.Up * TyphonSeat.ViewHeight;
		// Up close, anyone in front will do
		float least = reach < 6 ? 0.5f : 0.94f, best = float.MinValue;
		GameObject found = null;
		foreach ( var victim in Victims( Scene, WorldPosition, reach * Space.Metre, this ) )
		{
			var to = MiddleOf( victim ) - from;
			float straight = reach < 6 ? to.WithZ( 0 ).Normal.Dot( way.WithZ( 0 ).Normal ) : to.Normal.Dot( way );
			// People before things
			bool alive = victim.GetComponent<BaseNpc>() is not null || victim.GetComponent<PlayerController>() is not null;
			float worth = straight + (alive ? 0.3f : 0) - to.Length * 0.00005f;
			if ( straight < least || worth <= best || !Sees( victim ) )
				continue;
			(found, best) = (victim, worth);
		}
		return found;
	}

	/// <summary>Goes over the ground, and falls.</summary>
	void Walk( Vector3 wish, float speed, float delta )
	{
		if ( GetComponent<CharacterController>() is not { } feet )
			return;

		bool free = Action is null;
		if ( Disguise is not null )
			speed *= 0.45f;
		if ( feet.IsOnGround )
		{
			// A move takes it where that goes
			var to = free ? wish * speed : Vector3.Zero;
			feet.Velocity = Vector3.Lerp( feet.Velocity.WithZ( 0 ), to, 1 - MathF.Exp( -delta * (free ? 10 : 16) ) );
		}
		else
		{
			feet.Velocity += Scene.PhysicsWorld.Gravity * delta;
			if ( free && wish.Length > 0.1f )
				feet.Velocity = Vector3.Lerp( feet.Velocity, (wish * speed).WithZ( feet.Velocity.z ), 1 - MathF.Exp( -delta * 1.5f ) );
		}

		feet.Velocity = AroundPeople( feet.Velocity, delta );
		feet.Move();
		drift = feet.Velocity.WithZ( 0 );
		InAir = !feet.IsOnGround;
		if ( free && wish.Length > 0.1f )
			TurnTo( WorldPosition + wish * 100, delta );
	}

	/// <summary>Keeps it from walking through people, unless it's in one already.</summary>
	Vector3 AroundPeople( Vector3 velocity, float delta )
	{
		var step = velocity.WithZ( 0 ) * delta;
		if ( step.Length < 0.01f )
			return velocity;
		var trace = Scene.Trace.Sphere( Kind.Radius * 0.8f * Space.Metre, Middle, Middle + step ).IgnoreGameObjectHierarchy( GameObject ).WithAnyTags( "npc", "player" ).Run();
		return !trace.Hit || trace.StartedSolid ? velocity : velocity.WithZ( 0 ).SubtractDirection( trace.Normal.WithZ( 0 ).Normal ).WithZ( velocity.z );
	}

	/// <summary>Floats, along whatever is in the way, and never quite touches the ground.</summary>
	void Fly( Vector3 to, float delta )
	{
		if ( Action is not null )
			to *= 0.35f;
		drift = Vector3.Lerp( drift, to, 1 - MathF.Exp( -delta * 3 ) );
		float radius = Kind.Radius * Space.Metre;
		var step = drift * delta;
		for ( int i = 0; i < 3 && step.Length > 0.01f; i++ )
		{
			var trace = Scene.Trace.Sphere( radius, Middle, Middle + step ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "player", "npc" ).Run();
			if ( !trace.Hit )
			{
				WorldPosition += step;
				break;
			}
			if ( trace.StartedSolid )
			{
				WorldPosition += trace.Normal * 60 * delta + Vector3.Up * 30 * delta;
				break;
			}
			WorldPosition += step * trace.Fraction + trace.Normal * 0.1f;
			step = (step * (1 - trace.Fraction)).SubtractDirection( trace.Normal );
			drift = drift.SubtractDirection( trace.Normal );
		}

		float low = Below( WorldPosition ).z + Kind.Hover * Space.Metre;
		if ( WorldPosition.z < low )
		{
			WorldPosition = WorldPosition.WithZ( MathX.Lerp( WorldPosition.z, low, 1 - MathF.Exp( -delta * 6 ) ) );
			drift = drift.WithZ( MathF.Max( drift.z, 0 ) );
		}
	}

	/// <summary>Throws itself into the air.</summary>
	void Throw( Vector3 velocity )
	{
		if ( !Playable )
		{
			Launch( velocity );
			return;
		}
		if ( GetComponent<CharacterController>() is not { } feet )
			return;
		feet.Velocity = Vector3.Zero;
		feet.Punch( velocity );
		InAir = true;
	}

	/// <summary>What a Mimic passes itself off as, or null.</summary>
	[Sync( SyncFlags.FromHost ), Change( nameof( OnDisguised ) )] public string Disguise { get; private set; }
	[Sync( SyncFlags.FromHost )] Color DisguiseTint { get; set; }

	GameObject shell;

	/// <summary>Becomes what its player looks at, if that's something of a size to be. Host only.</summary>
	void Hide()
	{
		ModelRenderer best = null;
		float nearest = 60;
		if ( Aim.Distance( WorldPosition ) > 14 * Space.Metre )
			return;
		foreach ( var found in Scene.FindInPhysics( new Sphere( Aim, nearest ) ) )
		{
			if ( found.GetComponentInParent<BaseNpc>() is not null || found.GetComponentInParent<PlayerController>() is not null )
				continue;
			var looks = found.GetComponentInParent<ModelRenderer>() ?? found.GetComponentInChildren<ModelRenderer>();
			if ( !Suits( looks, 5, 160 ) )
				continue;
			float far = looks.Bounds.ClosestPoint( Aim ).Distance( Aim );
			if ( far < nearest )
				(best, nearest) = (looks, far);
		}
		if ( best is null )
			return;

		HideAs( best.Model.Name, best.Tint );
	}

	void OnDisguised( string before, string after )
	{
		shell?.Destroy();
		shell = null;
		if ( !Renderer.IsValid() )
			return;
		Renderer.Enabled = after is null;
		if ( after is null )
			return;

		var model = Model.Load( after );
		shell = new GameObject( GameObject, true, "Disguise" ) { LocalPosition = Vector3.Up * -model.Bounds.Mins.z };
		shell.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var looks = shell.AddComponent<ModelRenderer>();
		looks.Model = model;
		looks.Tint = DisguiseTint;
	}

	/// <summary>Whoever is becoming it, until they're in it. Host only.</summary>
	internal PlayerController Of { get; set; }

	/// <summary>It's somebody who changed, and goes when they're themselves again.</summary>
	[Sync( SyncFlags.FromHost )] internal bool Changed { get; set; }

	void TakeIn()
	{
		if ( Chair is not { IsOccupied: false } chair || !Of.IsValid() || Of.GetComponentInParent<BaseChair>() is not null )
			return;
		chair.Take( Of );
		Of = null;
	}

	/// <summary>They're themselves again, and it's gone. Host only.</summary>
	internal void Release( PlayerController player )
	{
		released = true;
		Chair?.Eject( player );
	}

	bool released;

	/// <summary>They've left it, so there's nothing of it any more. Host only.</summary>
	void ChangeBack()
	{
		if ( released )
		{
			DestroyGameObject();
			return;
		}
		TyphonBurst.Make( Scene, Middle, MathF.Max( Kind.Height * Space.Metre * 0.5f, 40 ), BurstLook.Ink, "Play_Power_Mimic_Out", TyphonDress.Pops );
		DestroyGameObject();
	}

	PlayerController shownTo;
	TimeSince sinceShown;
	TimeUntil lookAgain;
	GameObject marked;

	/// <summary>Keeps the seat level and above it, for the camera that circles it, and tells its player how it's doing.</summary>
	void UpdateView()
	{
		if ( Chair is not { } chair )
			return;
		chair.WorldRotation = Rotation.Identity;
		chair.WorldPosition = WorldPosition + Vector3.Up * (Kind.Height * 1.1f * Space.Metre + 12 - TyphonSeat.ViewHeight);

		// Out of one in the air is out onto the ground
		if ( Kind.Gait == Gait.Hover && Pilot is not null )
		{
			float ground = Below( WorldPosition ).z + 10;
			foreach ( var exit in chair.ExitPoints.Where( x => x.IsValid() ) )
				exit.WorldPosition = exit.WorldPosition.WithZ( ground );
		}

		if ( Pilot is not { IsProxy: false } pilot || !Scene.Camera.IsValid() || Application.IsDedicatedServer )
		{
			shownTo = null;
			return;
		}

		LookWhereCameraDoes( pilot );
		if ( pilot != shownTo )
		{
			shownTo = pilot;
			sinceShown = 0;
		}

		var hud = Scene.Camera.Hud;
		if ( lookAgain )
		{
			lookAgain = 0.15f;
			marked = AimedAt( pilot.EyeAngles.ToRotation().Forward, Kind.Controls.SelectMany( x => x.Moves ).Select( Kind.Find ).Select( x => x.Far ).DefaultIfEmpty( 3 ).Max() );
		}
		hud.DrawCircle( new Vector2( Screen.Width / 2, Screen.Height / 2 ), 5, Color.White.WithAlpha( 0.8f ) );
		if ( marked.IsValid() )
		{
			var at = Scene.Camera.PointToScreenPixels( MiddleOf( marked ), out bool behind );
			if ( !behind )
				hud.DrawCircle( at, 9, new Color( 1, 0.35f, 0.25f, 0.9f ) );
		}

		float width = MathF.Min( Screen.Width * 0.3f, 460 ), height = 14;
		var corner = new Vector2( (Screen.Width - width) / 2, Screen.Height - 80 );
		hud.DrawRect( new Rect( corner.x - 2, corner.y - 2, width + 4, height + 4 ), Color.Black.WithAlpha( 0.6f ) );
		hud.DrawRect( new Rect( corner.x, corner.y, width * Math.Clamp( Health / MathF.Max( MaxHealth, 1 ), 0, 1 ), height ), new Color( 0.45f, 0.4f, 0.95f ) );
		hud.DrawText( DisplayName, 20, Color.White, new Vector2( Screen.Width / 2, corner.y - 20 ), TextFlag.Center );

		if ( Veiled )
			hud.DrawText( "Nobody can see you", 16, new Color( 0.75f, 0.7f, 1, 0.8f ), new Vector2( Screen.Width / 2, corner.y - 44 ), TextFlag.Center );

		if ( sinceShown > 14 )
			return;
		int line = 0;
		foreach ( var text in Kind.Controls.Select( x => $"{x.Key}: {x.Label}" ).Concat( Others() ) )
			hud.DrawText( text, 17, Color.White.WithAlpha( Math.Clamp( 14 - sinceShown, 0, 1 ) ), new Vector2( 40, Screen.Height * 0.3f + line++ * 26 ), TextFlag.LeftCenter );
	}

	IEnumerable<string> Others()
	{
		if ( Kind.Mimics )
			yield return "R: turn into what you look at, or back";
		if ( Kind.Mimics )
		{
			yield return "Run at a wall + Space: cling to it";
			yield return "On a wall, Space: leap off, Ctrl: let go";
		}
		if ( Kind.Unseen )
			yield return "R: be seen, or not";
		if ( Kind.Shield )
			yield return "R: call other Typhon to whom you look at";
		if ( Kind.Lurks )
			yield return "2: crouch and wait, and strike out of that";
		if ( Kind.Gait == Gait.Ground && Kind.Jump > 0 )
			yield return "Space: jump";
		if ( Kind.Gait == Gait.Hover )
			yield return "Space, Ctrl: up, down";
		if ( Kind.Gait != Gait.Still )
			yield return "Shift, Alt: faster, slower";
		if ( Kind.Rig.Notice is not null )
			yield return "1: taunt";
		yield return Changed ? "E: be yourself again" : "E: leave";
	}

	/// <summary>
	/// The camera around a seat keeps a direction of its own, apart from that of the player's eyes. What they aim at is
	/// what they see, so the eyes follow the camera.
	/// </summary>
	void LookWhereCameraDoes( PlayerController pilot )
	{
		var way = Chair.WorldPosition + Vector3.Up * TyphonSeat.ViewHeight - Scene.Camera.WorldPosition;
		if ( !pilot.ThirdPerson || way.Length < 30 || way.Length > 3000 )
			return;
		// A shaking camera isn't worth following
		if ( Chair.Settled && Vector3.GetAngle( way, pilot.EyeAngles.ToRotation().Forward ) > 0.7f )
			pilot.EyeAngles = way.EulerAngles.WithRoll( 0 );
	}

	bool IPressable.CanPress( IPressable.Event e ) => Playable && !dying && Ready && e.Source is PlayerController player && Chair?.CanEnter( player ) == true;
	bool IPressable.Press( IPressable.Event e ) => Chair?.Press( e ) == true;
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => Playable && !dying && Pilot is null ? new IPressable.Tooltip( $"Play as {DisplayName}", "pets", "" ) : null;
}
