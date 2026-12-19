using System;
using System.Threading.Tasks;
using SpawnDev.SpawnJS.JSObjects;

namespace SpawnDev.SpawnJS.Demo.UnitTests
{
    /// <summary>
    /// The Web Bluetooth discovery overloads against a JS stub (no adapter needed): each plural method with no UUID passes ZERO JS arguments (all
    /// accessible entries), with a UUID exactly one unchanged argument (string as a string, a numeric alias as a number); several results come
    /// back as typed wrappers; a rejected promise reaches the caller. The stub stands in for the server, the service and the characteristic.
    /// </summary>
    public static class BluetoothOverloadTests
    {
        const string Stub = @"(() => {
            const s = { calls: [] };
            const rec = (name) => function () { s.calls.push({ name, n: arguments.length, a0: arguments[0], t0: typeof arguments[0] }); return Promise.resolve([{ uuid: 'a' }, { uuid: 'b' }]); };
            const one = (name) => function () { s.calls.push({ name, n: arguments.length, a0: arguments[0], t0: typeof arguments[0] }); return Promise.resolve({ uuid: 'one' }); };
            for (const m of ['getPrimaryServices', 'getCharacteristics', 'getDescriptors', 'getIncludedServices']) s[m] = rec(m);
            for (const m of ['getPrimaryService', 'getCharacteristic', 'getIncludedService']) s[m] = one(m);
            s.getDescriptor = function () { return Promise.reject(new Error('stub rejected')); };
            globalThis.__spawnBtStub = s;
            return 1;
        })()";

        static string LastCall(SpawnJSRuntime js) => js.Call<string, string>("eval", "JSON.stringify(__spawnBtStub.calls[__spawnBtStub.calls.length - 1])");

        static void Expect(SpawnJSRuntime js, string name, int n, string? a0Json, string t0)
        {
            var got = LastCall(js);
            var want = a0Json == null ? $"{{\"name\":\"{name}\",\"n\":{n},\"t0\":\"{t0}\"}}" : $"{{\"name\":\"{name}\",\"n\":{n},\"a0\":{a0Json},\"t0\":\"{t0}\"}}";
            if (got != want) throw new Exception($"call recorded as {got}, expected {want}");
        }

        static void TwoUuids<T>(T[] got, Func<T, string> uuid) where T : IDisposable
        {
            try
            {
                if (got.Length != 2 || uuid(got[0]) != "a" || uuid(got[1]) != "b") throw new Exception($"got {got.Length} results");
            }
            finally { foreach (var o in got) o.Dispose(); }
        }

        /// <summary>Registers this group's cases with the harness's async test wrapper.</summary>
        /// <param name="testAsync">The suite's TestAsync(name, body) helper.</param>
        public static async Task Run(Func<string, Func<Task>, Task> testAsync)
        {
            var js = SpawnJSRuntime.Instance;
            js.Call<string, int>("eval", Stub);
            using var server = js.Get<BluetoothRemoteGATTServer>("__spawnBtStub");
            using var service = js.Get<BluetoothRemoteGATTService>("__spawnBtStub");
            using var characteristic = js.Get<BluetoothRemoteGATTCharacteristic>("__spawnBtStub");

            await testAsync("Bluetooth.GetPrimaryServices_AllAndFiltered", async () =>
            {
                TwoUuids(await server.GetPrimaryServices(), o => o.UUID); Expect(js, "getPrimaryServices", 0, null, "undefined");
                TwoUuids(await server.GetPrimaryServices("battery_service"), o => o.UUID); Expect(js, "getPrimaryServices", 1, "\"battery_service\"", "string");
                TwoUuids(await server.GetPrimaryServices(0x180Fu), o => o.UUID); Expect(js, "getPrimaryServices", 1, "6159", "number");
                using var one = await server.GetPrimaryService(0x180Fu); Expect(js, "getPrimaryService", 1, "6159", "number");
            });
            await testAsync("Bluetooth.GetCharacteristics_AllAndFiltered", async () =>
            {
                TwoUuids(await service.GetCharacteristics(), o => o.UUID); Expect(js, "getCharacteristics", 0, null, "undefined");
                TwoUuids(await service.GetCharacteristics("battery_level"), o => o.UUID); Expect(js, "getCharacteristics", 1, "\"battery_level\"", "string");
                TwoUuids(await service.GetCharacteristics(0x2A19u), o => o.UUID); Expect(js, "getCharacteristics", 1, "10777", "number");
                using var one = await service.GetCharacteristic(0x2A19u); Expect(js, "getCharacteristic", 1, "10777", "number");
            });
            await testAsync("Bluetooth.GetDescriptors_AllAndFiltered", async () =>
            {
                TwoUuids(await characteristic.GetDescriptors(), o => o.UUID); Expect(js, "getDescriptors", 0, null, "undefined");
                TwoUuids(await characteristic.GetDescriptors("gatt.client_characteristic_configuration"), o => o.UUID);
                Expect(js, "getDescriptors", 1, "\"gatt.client_characteristic_configuration\"", "string");
                TwoUuids(await characteristic.GetDescriptors(0x2902u), o => o.UUID); Expect(js, "getDescriptors", 1, "10498", "number");
            });
            await testAsync("Bluetooth.GetIncludedServices_AllAndFiltered", async () =>
            {
                TwoUuids(await service.GetIncludedServices(), o => o.UUID); Expect(js, "getIncludedServices", 0, null, "undefined");
                TwoUuids(await service.GetIncludedServices("battery_service"), o => o.UUID); Expect(js, "getIncludedServices", 1, "\"battery_service\"", "string");
                TwoUuids(await service.GetIncludedServices(0x180Fu), o => o.UUID); Expect(js, "getIncludedServices", 1, "6159", "number");
                using var one = await service.GetIncludedService("battery_service"); Expect(js, "getIncludedService", 1, "\"battery_service\"", "string");
            });
            await testAsync("Bluetooth.RejectedPromiseReachesTheCaller", async () =>
            {
                bool threw = false;
                try { using var d = await characteristic.GetDescriptor("x"); } catch { threw = true; }
                if (!threw) throw new Exception("GetDescriptor did not throw for a rejected promise");
            });
        }
    }
}
