using GoldSrc.HalfLife;
using GoldSrc.Maps;
using System;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class MapValve : MapEntity, Component.IPressable
{
	const float Reach = 128;
	const float ThinkInterval = 0.025f;
	const string LoopSample = "buttons/valve_turn.wav";

	[Property] public bool RequiresValve { get; set; }
	[Property] public string LockedMessage { get; set; }
	[Property] public string InstalledMessage { get; set; }
	[Property] public string LockedSample { get; set; }
	[Property] public string InstalledSample { get; set; }
	[Property] public float GoalDegrees { get; set; } = 359;
	[Property] public float StepDegrees { get; set; } = 2;
	[Property] public Angles StartAngles { get; set; }
	[Property] public Angles Axis { get; set; }
	[Property] public ModelRenderer Prop { get; set; }
	[Property] public Angles PropAngles { get; set; }
	[Property] public Angles PropAxis { get; set; }

	[Property, Sync( SyncFlags.FromHost )] public bool Installed { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public bool Completed { get; set; }
	[Property, Sync( SyncFlags.FromHost )] public float Degrees { get; set; }
	[Sync( SyncFlags.FromHost )] bool Turning { get; set; }

	TimeUntil _nextStep, _release, _soundDelay, _nextNotice;
	bool _held;
	SoundHandle _loop;
	SoundFile _loopSound;

	internal sealed record SavedValve( bool Installed, bool Completed, float Degrees );

	internal SavedValve CaptureValve() => new( Installed, Completed, Degrees );

	internal void RestoreValve( SavedValve state )
	{
		Installed = state.Installed;
		Completed = state.Completed;
		Degrees = state.Degrees;
	}

	bool IPressable.Press( IPressable.Event e ) => UseBy( e.Source.GameObject );
	bool IPressable.Pressing( IPressable.Event e ) => UseBy( e.Source.GameObject );
	public override void Trigger( GameObject activator = null ) => UseBy( activator );

	bool UseBy( GameObject activator )
	{
		var player = activator?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || Completed || !CanTrigger ) return false;
		UseValve( player );
		return true;
	}

	[Rpc.Host]
	void UseValve( PlayerController player )
	{
		if ( !CanTrigger || Completed || !player.IsValid() || MapState.PlayerVitals( player ) is not { Health: > 0 } ||
			(Rpc.Caller is not null && (player.Network.Owner ?? Connection.Local) != Rpc.Caller) ||
			player.WorldPosition.DistanceSquared( WorldPosition ) > Reach * Reach ) return;

		if ( RequiresValve && !Installed )
		{
			var inventory = player.GetComponent<BaseInventoryComponent>();
			var valve = inventory?.Items.OfType<ValvePickup>().FirstOrDefault( item => item.IsValid() );
			if ( !valve.IsValid() )
			{
				if ( _nextNotice <= 0 )
				{
					_nextNotice = 0.6f;
					Notify( player, LockedMessage, LockedSample );
				}
				return;
			}
			inventory.Remove( valve );
			if ( valve.IsValid() && valve.Inventory == inventory ) return;
			Installed = true;
			Notify( player, InstalledMessage, InstalledSample );
			return;
		}

		_release = ThinkInterval * 2;
		if ( !_held )
		{
			_held = true;
			_soundDelay = 0.31f;
			Play( "buttons/valve_start.wav" );
		}
		if ( _soundDelay <= 0 ) Turning = true;
		if ( _nextStep > 0 ) return;
		_nextStep = ThinkInterval;
		Degrees = MathF.Min( Degrees + StepDegrees, 359 );
		if ( Degrees < GoalDegrees ) return;

		Completed = true;
		Turning = false;
		Play( "buttons/valve_end.wav" );
		Fire( OnTrigger, GameObject );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Completed || _release > 0 ) return;
		_held = Turning = false;
		if ( Degrees <= 0 || _nextStep > 0 ) return;
		_nextStep = ThinkInterval;
		Degrees = MathF.Max( 0, Degrees - StepDegrees );
	}

	protected override void OnUpdate()
	{
		WorldRotation = Rotation.From( StartAngles + Axis * Degrees );
		if ( Prop.IsValid() )
		{
			Prop.Enabled = !RequiresValve || Installed;
			Prop.WorldRotation = Rotation.From( PropAngles + PropAxis * Degrees );
		}
		if ( !Turning )
		{
			_loop?.Stop();
			_loop = null;
			return;
		}
		if ( Application.IsDedicatedServer || _loop.IsValid() && _loop.IsPlaying ) return;
		if ( Sandbox.Mounting.Directory.Get( "cof" ) is not GameMount mount || mount.NpcAudio.Find( LoopSample ) is not { } path ) return;
		_loopSound ??= SoundFile.Load( path );
		_loop = GoldSrcSoundEvents.Play( _loopSound, WorldPosition );
	}

	void Notify( PlayerController player, string message, string sample )
	{
		if ( !string.IsNullOrEmpty( sample ) ) Play( sample );
		if ( string.IsNullOrEmpty( message ) ) return;
		using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Local ) ) ShowMessage( message );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowMessage( string message )
	{
		Scene.GetSystem<MessageDisplay>()?.Show( new TitleMessage
		{
			Text = message,
			Position = new Vector2( -1, 0.42f ),
			Color = Color.White,
			HoldTime = 3
		} );
	}

	void Play( string sample )
	{
		if ( Sandbox.Mounting.Directory.Get( "cof" ) is GameMount mount )
			mount.NpcAudio.Emit( sample, WorldPosition, attenuation: 0.8f );
	}

	protected override void OnDisabled() => _loop?.Stop();
}
