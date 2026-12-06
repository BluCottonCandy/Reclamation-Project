using Robust.Shared.Prototypes;
using Content.Shared.Power;

namespace Content.Server.Power.Components
{
    [RegisterComponent]
    public sealed partial class CablePlacerComponent : Component
    {
        [DataField("cablePrototypeID")]
        public EntProtoId? CablePrototypeId = "CableHV";

        /// <summary>Can lay an exposed cable across a finished, sturdy floor.</summary>
        [DataField]
        public bool SurfaceCable;

        [DataField("blockingWireType")]
        public CableType BlockingCableType = CableType.HighVoltage;
    }
}
