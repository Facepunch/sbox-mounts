using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Prey.Audio;

namespace Prey;

/// <summary>What's to be heard of a robot, by its machinery and out of its mouth. Every machine works that out for itself.</summary>
public sealed class RobotSounds : Component
{
	/// <summary>Further off than this there's nothing to hear of it.</summary>
	const float Earshot = 60 * Space.Metre;

	Robot robot;
	SoundSource works, mouth;
	RobotVoice voice;
	string kindId, ongoing;
	TyphonMood mood;
	RobotStage stage;
	bool living, dead, firing, open, stunned;
	int count = -1;
	float age, turned, idle;
	Move doing;
	TimeUntil quiet, nextTurn;

	/// <summary>What a move sounds like: as it begins, once it fires, and what of that has to be told to end.</summary>
	static readonly Dictionary<string, (string Begins, string Fires, string Ends)> moves = new()
	{
		["zap"] = ("Play_Operator_Sparkler_Zap", null, null),
		["swipe"] = ("Play_Operator_Military_LaserFire_Telegraph", "Play_Operator_Military_LaserFire_Start", "Play_Operator_Military_LaserFire_Stop"),
		["strafe"] = ("Play_Operator_Military_LaserFire_Telegraph", "Play_Operator_Military_LaserFire_Start", "Play_Operator_Military_LaserFire_Stop"),
		["torch"] = (null, "Play_Operator_BlowTorch_Start", "Stop_Operator_BlowTorch_LP"),
		["scan"] = ("Play_Operator_Scan_LP", null, "Stop_Operator_Scan_LP"),
		["ram"] = ("Play_Operator_Corrupted_Orient", "Play_Operator_Corrupted_RAM", null),
		["stunned"] = ("Play_Operator_Disabled_Zap", null, null),
		["dazed"] = ("Play_Operator_Corrupted_Notice", null, null),
	};

	internal static void Add( Robot robot )
	{
		if ( !Application.IsHeadless && robot.GetComponent<RobotSounds>( true ) is null )
			OwnPart.AddTo<RobotSounds>( robot.GameObject );
	}

	protected override void OnStart()
	{
		robot = GetComponent<Robot>();
		_ = Load();
	}

	async Task Load()
	{
		if ( PreyGameMount.Current is not { } host || await host.GetSounds() is not { } shelf || !IsValid )
			return;
		(works, mouth) = (new SoundSource( shelf ), new SoundSource( shelf ) { Ceiling = Conversation.Loudest });
	}

	internal void Hurt()
	{
		if ( works is null || !quiet || voice is null )
			return;
		quiet = 0.4f;
		works.Play( voice.Hurt );
	}

	/// <summary>It says something, whatever it was saying.</summary>
	internal void Speak( string sound )
	{
		if ( mouth is null )
			return;
		mouth.Stop( 0.1f );
		mouth.Play( sound );
	}

	/// <summary>A turret's bullet goes off.</summary>
	internal void Shot( Vector3 at )
	{
		works?.Play( "Play_Turret_Fire" );
		works?.Play( "Play_Impact_Turret_Projectile", at );
	}

	/// <summary>It's done for. What's heard of that stays where it was.</summary>
	internal void Die()
	{
		dead = true;
		Quiet( 0.4f );
		if ( voice is not null )
			TyphonSpot.Leave( Scene, robot.Middle, new[] { voice.Death } );
	}

	void Quiet( float fade )
	{
		works?.Stop( fade );
		living = firing = false;
		ongoing = null;
	}

	protected override void OnUpdate()
	{
		if ( works is null )
			return;
		if ( !robot.IsValid() )
		{
			if ( living || !dead )
				Quiet( 0.5f );
			dead = true;
			// It may finish what it's saying
			mouth.Update();
			works.Update();
			return;
		}
		if ( !robot.Ready )
			return;

		works.Position = mouth.Position = robot.Middle;
		bool near = Sound.Listener.Position.Distance( works.Position ) < Earshot;
		if ( robot.KindId != kindId )
		{
			// Something else has it now
			kindId = robot.KindId;
			voice = robot.Kind.Voice;
			if ( living )
				Quiet( 0.5f );
		}
		if ( near && !dead && !robot.Dying )
		{
			if ( !living )
			{
				living = true;
				(mood, stage) = (TyphonMood.Idle, RobotStage.Whole);
				foreach ( var sound in voice.Living?.Split( ',' ) ?? Array.Empty<string>() )
					works.Play( sound );
			}
			State();
			if ( robot is RobotTurret turret )
				Turret( turret );
			else
				Turning();
		}
		else if ( living && !near )
			Quiet( 0.5f );
		if ( near )
			Moves();
		works.Update();
		mouth.Update();
	}

	void State()
	{
		bool corrupted = robot.Kind.Side == RobotSide.Corrupted;
		if ( robot.Mood != mood )
		{
			bool enters = mood != TyphonMood.Combat && robot.Mood == TyphonMood.Combat;
			mood = robot.Mood;
			if ( voice.Mood is { } to )
				works.Play( $"{to}_{(mood == TyphonMood.Combat ? "Combat" : mood == TyphonMood.Search ? "Search" : "Idle")}" );
			if ( enters )
			{
				works.Play( voice.Notice );
				if ( corrupted )
					works.Play( "Play_Operator_Corrupted_InCombat" );
			}
		}
		if ( robot.Stage != stage )
		{
			stage = robot.Stage;
			var name = stage switch { RobotStage.Whole => "Healthy", RobotStage.Damaged => corrupted ? "Damaged" : "Damage", _ => "Disabled" };
			if ( robot.Kind.IsTurret )
				works.Play( stage == RobotStage.Disabled ? "Play_Turret_Damage_LP" : "Stop_Turret_Damage_LP" );
			else
				works.Play( corrupted ? $"Play_Operator_Corrupted_{name}" : $"Play_Operator_{name}_State" );
		}
	}

	void Turret( RobotTurret turret )
	{
		if ( turret.Open != open )
		{
			open = turret.Open;
			works.Play( open ? "Play_Turret_Open" : "Play_Turret_Close" );
		}
		if ( turret.Stunned != stunned )
		{
			stunned = turret.Stunned;
			works.Play( stunned ? "Play_Turret_Stunned_LP" : "Stop_Turret_Stunned_LP" );
		}
		if ( MathF.Abs( turret.Yaw - turned ) < 12 || !nextTurn )
			return;
		turned = turret.Yaw;
		nextTurn = 0.35f;
		works.Play( "Play_Turret_mvmt_B" );
	}

	/// <summary>It makes a sound as it turns, and as it gets under way.</summary>
	void Turning()
	{
		float yaw = robot.WorldRotation.Yaw();
		bool moving = robot.Speed > 45;
		if ( moving && idle <= 0 && nextTurn )
		{
			nextTurn = 1.5f;
			works.Play( voice.Move );
		}
		idle = moving ? 1 : MathF.Max( idle - Time.Delta, 0 );
		if ( MathF.Abs( MathX.DeltaDegrees( yaw, turned ) ) < 50 )
			return;
		turned = yaw;
		if ( !nextTurn )
			return;
		nextTurn = 1.2f;
		works.Play( voice.Turn );
	}

	/// <summary>What its current move sounds like, as far as that has got.</summary>
	void Moves()
	{
		if ( robot.ActionCount != count )
		{
			(count, doing, age) = (robot.ActionCount, robot.Shown?.Move, -0.001f);
			End();
			if ( doing is not null && moves.TryGetValue( doing.Name, out var with ) )
			{
				var begins = with.Begins;
				if ( doing.Kind == MoveKind.Scan && robot.Kind.Help == RobotHelp.Suit )
					(begins, with.Ends) = ("Play_Operator_Repair_Start_LP", "Stop_Operator_Repair_LP");
				works.Play( begins );
				if ( with.Fires is null )
					ongoing = with.Ends;
			}
		}
		if ( robot.Firing != firing )
		{
			firing = robot.Firing;
			if ( doing is not null && moves.TryGetValue( doing.Name, out var with ) && with.Fires is not null )
			{
				if ( firing )
				{
					works.Play( with.Fires );
					ongoing = with.Ends;
				}
				else
					End();
			}
		}
		if ( robot.Shown is not { } shown || shown.Move is not { } move || move != doing )
			return;

		float now = shown.Age, begun = 0;
		var rig = robot.Assets.Rig;
		foreach ( var part in move.Clips )
		{
			if ( rig.Clip( part ) is not { } clip )
				continue;
			foreach ( var (at, sound) in rig.Heard.GetValueOrDefault( clip.Name, Array.Empty<(float, string)>() ) )
			{
				float moment = begun + at * clip.Length;
				if ( moment > age && moment <= now )
					works.Play( sound );
			}
			begun += clip.Length;
		}
		if ( move.Kind == MoveKind.Zap && move.Hits.Length > 0 && shown.LastBegins + move.Hits[0] is var hits && hits > age && hits <= now )
			works.Play( "Play_Operator_CRPT_Medical_Corrupt_Zap" );
		age = now;
	}

	void End()
	{
		if ( ongoing is not null )
			works.Play( ongoing );
		ongoing = null;
	}

	protected override void OnDisabled() => Silence();
	protected override void OnDestroy() => Silence();

	void Silence()
	{
		Quiet( 0.15f );
		mouth?.Stop( 0.15f );
	}
}
