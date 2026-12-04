using System;
using GtaMp.Shared;

namespace GtaMp.Tests
{
    internal sealed class FakeClock : IClock
    {
        public double NowSeconds { get; set; }
    }

    internal static class TestData
    {
        public static PlayerState State(
            ushort sequence = 1,
            float x = 100f,
            float y = 20f,
            float z = 10f,
            float heading = 90f,
            float vx = 1f,
            float vy = 2f,
            float vz = 0f,
            byte health = 200,
            MovementState movement = MovementState.Walk,
            uint weapon = 0x1B06D571,
            bool inVehicle = false,
            uint vehicleModel = 0,
            byte seat = 0,
            float vehicleX = 0f,
            float vehicleY = 0f,
            float vehicleZ = 0f,
            float vehicleRx = 0f,
            float vehicleRy = 0f,
            float vehicleRz = 0f,
            float vehicleSpeed = 0f)
        {
            return new PlayerState
            {
                Sequence = sequence,
                Position = new Vec3(x, y, z),
                Heading = heading,
                Velocity = new Vec3(vx, vy, vz),
                Health = health,
                Movement = movement,
                WeaponHash = weapon,
                InVehicle = inVehicle,
                VehicleModel = vehicleModel,
                SeatIndex = seat,
                VehiclePosition = new Vec3(vehicleX, vehicleY, vehicleZ),
                VehicleRotation = new Vec3(vehicleRx, vehicleRy, vehicleRz),
                VehicleSpeed = vehicleSpeed
            };
        }
    }
}
