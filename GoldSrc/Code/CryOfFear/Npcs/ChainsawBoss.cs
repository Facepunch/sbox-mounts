using GoldSrc.HalfLife;
using System;

namespace GoldSrc.CryOfFear;

[Title( "Sawer" ), Category( "Cry of Fear" )]
[NpcDefinition( "monster_bosschainsaw", "chainsawguy", MonsterClass.AlienMonster, 80, 16, 100, 233.27f,
	Mount = "cof", Attack = NpcAttack.Melee, Range = 64, Blood = Npc.BloodColor.Red )]
public sealed class ChainsawBoss : CryOfFearMeleeNpc
{
	const int ExposureThreshold = 70;
	const float SawReach = 70;
	const string MotorSample = "boss/sawer/chainsaw_loop.wav";

	[Sync( SyncFlags.FromHost )] bool EyeOpen { get; set; }
	[Sync( SyncFlags.FromHost )] bool MotorRunning { get; set; }

	int _armorHits;
	TimeUntil _flinchCooldown;
	TimeUntil _startMotor = 2;
	SoundFile _motorSample;
	SoundHandle _motor;

	internal override NpcSounds Sounds { get; } = new( Alert: "boss/sawer/sawer_alert" );
	internal override IEnumerable<StudioSequence> ExtraSequences => [..base.ExtraSequences, Find( "run" ), Find( "hurt" )];
	internal override StudioSequence MovementSequence( float speed ) =>
		speed >= Definition.Speed * 0.8f ? Find( "run" ) : base.MovementSequence( speed );

	internal override void OnModelLoaded( ModelLoader loader ) => EyeHeight = 28;

	protected override void Think()
	{
		if ( _startMotor <= 0 ) MotorRunning = true;
		base.Think();
	}

	internal override void ModifyDamage( Component.IDamageable.DamageEvent hit )
	{
		var info = hit.DamageInfo;
		var groups = HitGroups( info );
		var bullet = info.Tags.Has( "bullet" );
		if ( !HitStudioModel( info ) )
		{
			hit.AcceptedDamage *= bullet ? 0.3f : EyeOpen ? 1 : 0;
			return;
		}

		if ( EyeOpen && groups.Has( "hitgroup_9" ) )
		{
			hit.AcceptedDamage = bullet ? 0.9f : 3;
			if ( Game.Random.Int( 0, 1 ) == 0 )
				EmitSound( "boss/sawer/sawer_pain", WorldPosition, pitch: Game.Random.Int( 95, 104 ) / 100f );
			return;
		}

		hit.AcceptedDamage = 0;
		if ( groups.Has( "hitgroup_8" ) || EyeOpen ) return;
		if ( ShouldShowArmorImpact() ) ArmorRicochet.Show( info.Position, 2 );

		_armorHits = (int)Math.Min( ExposureThreshold, _armorHits + Math.Max( info.Damage, 0 ) );
		if ( _armorHits < ExposureThreshold || Find( "hurt" ) is not { } hurt ) return;

		_armorHits = 0;
		EyeOpen = true;
		Movement?.Stop();
		PlayAction( hurt );
		EmitSound( "boss/sawer/eye_open.wav", WorldPosition, attenuation: 0.8f );
	}

	internal override StudioSequence SelectFlinch( Component.IDamageable.DamageEvent damage )
	{
		if ( EyeOpen || damage.AcceptedDamage <= 0 || _flinchCooldown > 0 || SmallFlinch( damage.DamageInfo ) is not { } flinch ) return null;
		_flinchCooldown = 2;
		return flinch;
	}

	internal override void ShowWound( Component.IDamageable.DamageEvent hit )
	{
		if ( EyeOpen && HitGroups( hit.DamageInfo ).Has( "hitgroup_9" ) && hit.AcceptedDamage >= 1 )
			BloodEffects.Spray( BloodColor.Yellow, hit.DamageInfo.Position, (int)hit.AcceptedDamage, "cof" );
		else base.ShowWound( hit );
	}

	internal override void HandleActionEvent( Mdl.Event e )
	{
		if ( e.Index == 1021 )
		{
			EyeOpen = false;
			return;
		}
		if ( e.Index is not (1 or 2 or 3) ) return;

		var ray = new Ray( WorldPosition + Vector3.Up * 50, WorldRotation.Forward );
		var victim = TraceMelee( ray, SawReach, 0, "slash", out _, useHitboxes: false );
		if ( victim?.GameObject.GetComponentInParent<PlayerController>() is { } player && ChainsawExecution.TryStart( this, player ) )
		{
			GameObject.Destroy();
			return;
		}

		if ( !victim.IsValid() )
			EmitSound( "boss/sawer/chainsaw_attack.wav", WorldPosition, pitch: Game.Random.Int( 95, 105 ) / 100f );
		if ( Game.Random.Int( 0, 1 ) == 1 )
			EmitSound( "boss/sawer/sawer_attack", WorldPosition, pitch: Game.Random.Int( 95, 105 ) / 100f );
	}

	internal override void FinishAction( string name )
	{
		if ( name == "hurt" ) EyeOpen = false;
	}

	internal override StudioSequence ChooseDeathSequence( ITagSet groups, Vector3 direction ) => Find( "flinch" );

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Renderer.IsValid() && Find( "hurt" ) is not null )
			Renderer.MaterialGroup = EyeOpen ? "Skin 1" : Skin > 0 ? $"Skin {Skin}" : null;
		if ( !MotorRunning || Health <= 0 || Application.IsDedicatedServer ) return;
		if ( _motorSample is null && Sandbox.Mounting.Directory.Get( "cof" ) is GameMount mount && mount.NpcAudio.Find( MotorSample ) is { } path )
			_motorSample = SoundFile.Load( path );
		if ( _motorSample is null ) return;
		if ( !_motor.IsValid() || !_motor.IsPlaying )
			_motor = GoldSrcSoundEvents.Play( _motorSample, WorldPosition, pitch: Game.Random.Int( 95, 104 ) / 100f );
		if ( _motor.IsValid() ) _motor.Position = WorldPosition;
	}

	protected override void OnDisabled()
	{
		_motor?.Stop();
		_motor = null;
		base.OnDisabled();
	}
}
