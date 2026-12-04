using Content.Shared._ReclamationProject.Blindness;
using Robust.Shared.Timing;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Content.Shared.CCVar;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Content.Shared.Eye.Blinding.Components;
using Robust.Shared.Configuration;

namespace Content.Client.Eye.Blinding
{
    public sealed class BlurryVisionOverlay : Overlay
    {
        [Dependency] private readonly IGameTiming _timing = default!;
        [Dependency] private readonly IEntityManager _entityManager = default!;
        [Dependency] private readonly IPlayerManager _playerManager = default!;
        [Dependency] private readonly IPrototypeManager _prototypeManager = default!;
        [Dependency] private readonly IConfigurationManager _configManager = default!;

        public override bool RequestScreenTexture => true;
        public override OverlaySpace Space => OverlaySpace.WorldSpace;
        private readonly ShaderInstance _cataractsShader;
        private readonly ShaderInstance _circleMaskShader;
        private readonly ShaderInstance _concentrationShader;
        private readonly ShaderInstance _greyscaleShader;
        private float _magnitude;
        private float _correctionPower = 2.0f;

        private const float Distortion_Pow = 2.0f; // Exponent for the distortion effect
        private const float Cloudiness_Pow = 1.0f; // Exponent for the cloudiness effect

        private const float NoMotion_Radius = 30.0f; // Base radius for the nomotion variant at its full strength
        private const float NoMotion_Pow = 0.2f; // Exponent for the nomotion variant's gradient
        private const float NoMotion_Max = 8.0f; // Max value for the nomotion variant's gradient
        private const float NoMotion_Mult = 0.75f; // Multiplier for the nomotion variant

        public BlurryVisionOverlay()
        {
            IoCManager.InjectDependencies(this);
            _cataractsShader = _prototypeManager.Index<ShaderPrototype>("Cataracts").InstanceUnique();
            _circleMaskShader = _prototypeManager.Index<ShaderPrototype>("CircleMask").InstanceUnique();
            _concentrationShader = _prototypeManager.Index<ShaderPrototype>("ReclamationBlindConcentration").InstanceUnique();
            _greyscaleShader = _prototypeManager.Index<ShaderPrototype>("GreyscaleFullscreen").InstanceUnique();

            _circleMaskShader.SetParameter("CircleMinDist", 0.0f);
            _circleMaskShader.SetParameter("CirclePow", NoMotion_Pow);
            _circleMaskShader.SetParameter("CircleMax", NoMotion_Max);
            _circleMaskShader.SetParameter("CircleMult", NoMotion_Mult);
        }

        protected override bool BeforeDraw(in OverlayDrawArgs args)
        {
            if (!_entityManager.TryGetComponent(_playerManager.LocalSession?.AttachedEntity, out EyeComponent? eyeComp))
                return false;

            if (args.Viewport.Eye != eyeComp.Eye)
                return false;

            var playerEntity = _playerManager.LocalSession?.AttachedEntity;

            if (playerEntity == null)
                return false;

            if (!_entityManager.TryGetComponent<BlurryVisionComponent>(playerEntity, out var blurComp))
                return false;

            if (blurComp.Magnitude <= 0)
                return false;

            if (_entityManager.TryGetComponent<BlindableComponent>(playerEntity, out var blindComp)
                && blindComp.IsBlind)
                return false;

            _magnitude = blurComp.Magnitude;
            _correctionPower = blurComp.CorrectionPower;
            return true;
        }

        protected override void Draw(in OverlayDrawArgs args)
        {
            if (ScreenTexture == null)
                return;

            var playerEntity = _playerManager.LocalSession?.AttachedEntity;

            var worldHandle = args.WorldHandle;
            var viewport = args.WorldBounds;
            var strength = (float) Math.Pow(Math.Min(_magnitude / BlurryVisionComponent.MaxMagnitude, 1.0f), _correctionPower);

            var zoom = 1.0f;
            if (_entityManager.TryGetComponent<EyeComponent>(playerEntity, out var eyeComponent))
            {
                zoom = eyeComponent.Zoom.X;
            }

            // While the cataracts shader is designed to be tame enough to keep motion sickness at bay, the general waviness means that those who are particularly sensitive to motion sickness will probably hurl.
            // So the reasonable alternative here is to replace it with a static effect! Specifically, one that replicates the blindness effect seen across most SS13 servers.
            var hasFocus = _entityManager.TryGetComponent<BlindConcentrationComponent>(playerEntity, out var focus);
            if (_configManager.GetCVar(CCVars.ReducedMotion) || hasFocus)
            {
                var tint = hasFocus ? BlindOverlay.AwarenessTint : Color.White;
                if (hasFocus)
                {
                    _greyscaleShader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
                    worldHandle.UseShader(_greyscaleShader);
                    worldHandle.DrawRect(viewport, tint);
                }

                _circleMaskShader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
                _circleMaskShader.SetParameter("Zoom", zoom);
                _circleMaskShader.SetParameter("CircleRadius", NoMotion_Radius / strength);

                var mask = _circleMaskShader;
                var progress = focus != null && playerEntity != null
                    ? _entityManager.System<BlindAwarenessSystem>().GetVisualProgress(playerEntity.Value, focus, _timing.CurTime)
                    : 0f;
                if (hasFocus && progress > 0f)
                {
                    _concentrationShader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
                    _concentrationShader.SetParameter("Focus", progress);
                    _concentrationShader.SetParameter("MaximumRadiusMultiplier", focus!.MaximumRadiusMultiplier);
                    _concentrationShader.SetParameter("Pulse", (float) _timing.CurTime.TotalSeconds * 2f);
                    _concentrationShader.SetParameter("Zoom", zoom);
                    _concentrationShader.SetParameter("Radius", NoMotion_Radius / strength);
                    _concentrationShader.SetParameter("MaskPower", NoMotion_Pow);
                    _concentrationShader.SetParameter("MaskMax", NoMotion_Max);
                    _concentrationShader.SetParameter("MaskMult", NoMotion_Mult);
                    mask = _concentrationShader;
                }
                worldHandle.UseShader(mask);
                worldHandle.DrawRect(viewport, tint);
                worldHandle.UseShader(null);
                return;
            }

            _cataractsShader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
            _cataractsShader.SetParameter("LIGHT_TEXTURE", args.Viewport.LightRenderTarget.Texture); // this is a little hacky but we spent way longer than we'd like to admit trying to do this a cleaner way to no avail

            _cataractsShader.SetParameter("Zoom", zoom);

            _cataractsShader.SetParameter("DistortionScalar", (float) Math.Pow(strength, Distortion_Pow));
            _cataractsShader.SetParameter("CloudinessScalar", (float) Math.Pow(strength, Cloudiness_Pow));

            worldHandle.UseShader(_cataractsShader);
            worldHandle.DrawRect(viewport, Color.White);
            worldHandle.UseShader(null);
        }
    }
}
