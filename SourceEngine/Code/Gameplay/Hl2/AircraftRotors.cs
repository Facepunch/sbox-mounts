using System;

namespace Source1.Hl2;

/// <summary>Mixes the flight loops at the local listener, as the dropship and gunship do in HL2.</summary>
public sealed class AircraftRotors : Component
{
	CreatureNpc _npc;
	SoundHandle _rotor, _near, _blast;
	bool _dropship;
	float _nearVolume, _farVolume = 1;

	protected override void OnEnabled()
	{
		if ( Application.IsHeadless ) return;
		_npc = GetComponent<CreatureNpc>( true );
		_dropship = _npc is Dropship;
		_rotor = Loop( _dropship ? "NPC_CombineDropship.RotorLoop" : "NPC_CombineGunship.RotorSound", 1 );
		_near = Loop( _dropship ? "NPC_CombineDropship.NearRotorLoop" : "NPC_CombineGunship.ExhaustSound", 0 );
		if ( !_dropship ) _blast = Loop( "NPC_CombineGunship.RotorBlastSound", 0 );
		_nearVolume = 0;
		_farVolume = 1;
	}

	SoundHandle Loop( string name, float volume )
	{
		if ( Sounds.Sound( name, MountContent.Of( GameObject ) ) is not { } sound ) return null;
		var handle = GameObject.PlaySound( sound );
		if ( handle is not null ) handle.Volume = volume;
		return handle;
	}

	protected override void OnUpdate()
	{
		if ( !_npc.IsValid() || _npc.Health <= 0 )
		{
			Stop();
			return;
		}
		if ( Scene.Camera is not { } camera ) return;
		if ( _dropship )
		{
			float near = Math.Clamp( (2500 - WorldPosition.Distance( camera.WorldPosition )) / 1500, 0, 1 );
			_nearVolume = _nearVolume.Approach( near, Time.Delta / 3 );
			_farVolume = _farVolume.Approach( 1 - near, Time.Delta / 3 );
			if ( _rotor is not null ) _rotor.Volume = _farVolume;
			if ( _near is not null ) _near.Volume = _nearVolume;
			return;
		}
		var rotor = _npc.Renderer?.GetAttachment( "rotor" )?.Position ?? WorldPosition;
		float horizontalDistanceSquared = (rotor - camera.WorldPosition).WithZ( 0 ).LengthSquared;
		if ( _near is not null ) _near.Volume = Gain( horizontalDistanceSquared, 900, 1800 );
		if ( _blast is not null ) _blast.Volume = Gain( horizontalDistanceSquared, 600, 700 );
	}

	static float Gain( float distanceSquared, float inner, float outer ) =>
		Math.Clamp( (outer * outer - distanceSquared) / (outer * outer - inner * inner), 0, 1 );

	protected override void OnDisabled() => Stop();

	void Stop()
	{
		_rotor?.Stop();
		_near?.Stop();
		_blast?.Stop();
		_rotor = _near = _blast = null;
	}
}
