using Sandbox.Npcs;
using Sandbox.Npcs.Schedules;

namespace Source1.Hl2;

/// <summary>Citizens choose a temperament at spawn and a looping Faceposer scene for their AI state.</summary>
public sealed class CitizenExpression : Component, INpcPart
{
	[Property] public bool Rebel { get; set; }
	BaseNpc _npc;
	ActorFace _face;
	string _temperament, _state;
	// The stock alert stand waits twenty quiet seconds before suggesting idle.
	const float AlertStandTime = 20;
	TimeUntil _idleAt;

	void INpcPart.OnNpcHurt( Component.IDamageable.DamageEvent damage ) => _idleAt = AlertStandTime;

	protected override void OnStart()
	{
		if ( !Networking.IsHost ) return;
		_npc = GetComponent<BaseNpc>();
		_face = GetComponent<ActorFace>();
		_temperament = Game.Random.Int( 0, Rebel ? 2 : 1 ) switch { 0 => "scared", 1 => "normal", _ => "angry" };
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || !_npc.IsValid() || !_face.IsValid() ) return;
		var senses = _npc.Senses;
		var inCombat = senses.IsValid() && (senses.VisibleHostiles.Count > 0 || senses.VisibleThreats.Count > 0);
		if ( inCombat || _npc.ActiveSchedule is CombatSearchSchedule or InvestigateSchedule || senses?.Disturbance is not null )
			_idleAt = AlertStandTime;
		var state = inCombat ? "combat" : _idleAt > 0 ? "alert" : "idle";
		if ( state == _state ) return;
		_state = state;
		_face.SetExpression( $"scenes/expressions/citizen_{_temperament}_{state}_01.vcd" );
	}
}
