using System;
using System.Text;

namespace JunkRace
{
    sealed class VehicleHudViewModel : IDisposable
    {
        readonly PlayerController player;
        Vehicle drivenVehicle;
        Vehicle inspectedVehicle;
        int inspectedRevision;

        internal VehicleHudViewModel(PlayerController player)
        {
            this.player = player;
            player.DrivingChanged += BindDriver;
            InGameMenu.VisibilityChanged += RefreshNitro;
            BindDriver(player.IsDriving ? player.CurrentVehicle : null);
        }

        internal event Action NitroChanged;
        internal bool NitroVisible { get; private set; }
        internal float NitroCharge { get; private set; }
        internal VehicleEstimate Estimate { get; private set; }
        internal string PartsText { get; private set; } = "";
        internal string CardTitle
        {
            get
            {
                if (inspectedVehicle == null) return "Машина";
                string name = inspectedVehicle.RootPart.DisplayName;
                if (player.IsDriving) return name + "  <size=18>(ты за рулём)</size>";
                if (player.IsSeated) return name + "  <size=18>(ты пассажир)</size>";
                return name;
            }
        }

        internal void Inspect(Vehicle vehicle)
        {
            if (vehicle == null)
            {
                inspectedVehicle = null;
                Estimate = default;
                PartsText = "";
                return;
            }
            if (vehicle == inspectedVehicle && inspectedRevision == vehicle.AssemblyRevision) return;

            inspectedVehicle = vehicle;
            inspectedRevision = vehicle.AssemblyRevision;
            Estimate = VehicleStats.Estimate(vehicle);
            var text = new StringBuilder();
            text.Append("<b>Детали (").Append(vehicle.PartCount).Append("):</b> ");
            for (int i = 0; i < vehicle.Parts.Count; i++)
            {
                if (i > 0) text.Append(", ");
                text.Append(vehicle.Parts[i].DisplayName);
            }
            PartsText = text.ToString();
        }

        void BindDriver(Vehicle vehicle)
        {
            if (drivenVehicle != null) drivenVehicle.NitroGaugeChanged -= RefreshNitro;
            drivenVehicle = vehicle;
            if (drivenVehicle != null) drivenVehicle.NitroGaugeChanged += RefreshNitro;
            RefreshNitro();
        }

        void RefreshNitro()
        {
            bool visible = drivenVehicle != null && drivenVehicle.HasNitro && !InGameMenu.IsOpen;
            float charge = visible ? drivenVehicle.NitroCharge : 0f;
            if (NitroVisible == visible && NitroCharge == charge) return;
            NitroVisible = visible;
            NitroCharge = charge;
            NitroChanged?.Invoke();
        }

        public void Dispose()
        {
            player.DrivingChanged -= BindDriver;
            InGameMenu.VisibilityChanged -= RefreshNitro;
            if (drivenVehicle != null) drivenVehicle.NitroGaugeChanged -= RefreshNitro;
        }
    }
}
