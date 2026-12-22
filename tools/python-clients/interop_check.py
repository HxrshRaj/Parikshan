"""Cross-stack interoperability check for the Parikshan simulator.

Talks to a running simulator with two independent, non-.NET client stacks:
pymodbus (Modbus TCP master, like a PLC/SCADA poller) and asyncua (OPC UA
client). Exits non-zero on the first mismatch.

    dotnet run --project src/EquipmentSimulator.Api      # in another terminal
    pip install -r tools/python-clients/requirements.txt
    python tools/python-clients/interop_check.py

All equipment is simulated. The script changes the simulator's state
(initialize, load, run, e-stop), so run it against a fresh instance.
"""
import asyncio
import sys

from asyncua import Client, ua
from pymodbus.client import ModbusTcpClient

HOST = "127.0.0.1"
MODBUS_PORT = 5020
OPCUA_URL = "opc.tcp://localhost:4840/Parikshan"
NS_URI = "urn:parikshan:equipment-simulator"
UNIT = 1
STATES = ["Idle", "Initializing", "Ready", "Running", "Paused", "Error", "Maintenance"]


def check(label, ok, detail=""):
    print(f"[{'PASS' if ok else 'FAIL'}] {label} {detail}")
    if not ok:
        sys.exit(1)


def modbus_cycle():
    client = ModbusTcpClient(HOST, port=MODBUS_PORT)
    check("modbus connect", client.connect())
    for code, name in [(1, "INITIALIZE"), (2, "LOAD"), (4, "RUN")]:
        client.write_register(0, code, slave=UNIT)
        result = client.read_holding_registers(1, count=1, slave=UNIT).registers[0]
        check(f"modbus command {name}", result == 0, f"(result register={result})")
    ir = client.read_input_registers(0, count=13, slave=UNIT).registers
    check("modbus state is Ready", STATES[ir[0]] == "Ready", f"(state code {ir[0]})")
    check("modbus wafers completed == 1", ir[2] == 1, f"({ir[2]})")
    raw = ir[10] - 65536 if ir[10] > 32767 else ir[10]
    temperature = raw / 100.0
    check("modbus temperature tag plausible", 50 <= temperature <= 80, f"({temperature} C, simulated)")
    client.write_register(0, 3, slave=UNIT)  # UNLOAD so OPC UA can load again
    client.close()


async def opcua_cycle():
    async with Client(url=OPCUA_URL) as client:
        ns = await client.get_namespace_index(NS_URI)
        robot = client.get_node(ua.NodeId("Robot", ns))
        state = await client.get_node(ua.NodeId("Robot.State", ns)).read_value()
        check("opcua read State", state == "Ready", f"({state})")
        temp = await client.get_node(ua.NodeId("Robot.Sensors.ChamberTemperatureC", ns)).read_value()
        check("opcua read temperature", 50 <= temp <= 80, f"({temp:.2f} C, simulated)")
        ack, msg = await robot.call_method(ua.NodeId("Robot.LoadWafer", ns), "PY-W001")
        check("opcua LoadWafer", ack == 0, f"({msg})")
        ack, msg = await robot.call_method(ua.NodeId("Robot.RunRecipe", ns), "PLASMA-ETCH")
        check("opcua RunRecipe approved", ack == 0, f"({msg})")
        ack, msg = await robot.call_method(ua.NodeId("Robot.RunRecipe", ns), "NOT-APPROVED")
        check("opcua RunRecipe unapproved refused", ack == 3, f"({msg})")
        ack, _ = await robot.call_method(ua.NodeId("Robot.EmergencyStop", ns))
        check("opcua EmergencyStop", ack == 0)
        state = await client.get_node(ua.NodeId("Robot.State", ns)).read_value()
        check("opcua state after e-stop", state == "Error", f"({state})")


if __name__ == "__main__":
    modbus_cycle()
    asyncio.run(opcua_cycle())
    print("interop check passed")
