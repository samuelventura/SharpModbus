using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace SharpModbus.Test
{
    public class CustomCommandTest
    {
        [Test]
        public void RtuCustomCommandTest()
        {
            var slave = new CustomSlaveStream(cmd => new ModbusRTUWrapper(cmd));
            var master = new ModbusMaster(slave, new ModbusRTUProtocol());
            var data = master.Execute(new ArchiveCommand(5, 0x01020304, 3)) as byte[];
            Assert.AreEqual(new byte[] { 0x05, 0x41, 0x01, 0x02, 0x03, 0x04, 0x03, 0xCF, 0xA8 }, slave.Request);
            Assert.AreEqual(new byte[] { 0xA0, 0xA1, 0xA2 }, data);
        }

        [Test]
        public void TcpCustomCommandTest()
        {
            var slave = new CustomSlaveStream(cmd => new ModbusTCPWrapper(cmd, 0));
            var master = new ModbusMaster(slave, new ModbusTCPProtocol());
            var data = master.Execute(new ArchiveCommand(5, 0x01020304, 3)) as byte[];
            Assert.AreEqual(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x07,
                0x05, 0x41, 0x01, 0x02, 0x03, 0x04, 0x03 }, slave.Request);
            Assert.AreEqual(new byte[] { 0xA0, 0xA1, 0xA2 }, data);
        }

        [Test]
        public void RtuCustomCommandExceptionTest()
        {
            var slave = new CustomSlaveStream(cmd => new ModbusRTUWrapper(cmd), 2);
            var master = new ModbusMaster(slave, new ModbusRTUProtocol());
            var ex = Assert.Throws<ModbusException>(() => master.Execute(new ArchiveCommand(5, 0x01020304, 3)));
            Assert.AreEqual(2, ex.Code);
        }

        [Test]
        public void TcpCustomCommandExceptionTest()
        {
            var slave = new CustomSlaveStream(cmd => new ModbusTCPWrapper(cmd, 0), 2);
            var master = new ModbusMaster(slave, new ModbusTCPProtocol());
            var ex = Assert.Throws<ModbusException>(() => master.Execute(new ArchiveCommand(5, 0x01020304, 3)));
            Assert.AreEqual(2, ex.Code);
        }
    }

    //sample vendor specific function 0x41 that reads count archive bytes at a given time
    public class ArchiveCommand : IModbusCommand
    {
        private readonly byte slave;
        private readonly uint time;
        private readonly byte count;

        public byte Code { get { return 0x41; } }
        public byte Slave { get { return slave; } }
        public ushort Address { get { return 0; } }
        public int RequestLength { get { return 7; } }
        public int ResponseLength { get { return 3 + count; } }

        public ArchiveCommand(byte slave, uint time, byte count)
        {
            this.slave = slave;
            this.time = time;
            this.count = count;
        }

        public void FillRequest(byte[] request, int offset)
        {
            request[offset + 0] = slave;
            request[offset + 1] = Code;
            request[offset + 2] = (byte)(time >> 24);
            request[offset + 3] = (byte)(time >> 16);
            request[offset + 4] = (byte)(time >> 8);
            request[offset + 5] = (byte)time;
            request[offset + 6] = count;
        }

        public object ParseResponse(byte[] response, int offset)
        {
            Tools.AssertEqual(response[offset + 0], slave, "Slave mismatch got {0} expected {1}");
            Tools.AssertEqual(response[offset + 1], Code, "Function mismatch got {0} expected {1}");
            Tools.AssertEqual(response[offset + 2], count, "Bytes mismatch got {0} expected {1}");
            var data = new byte[count];
            ModbusHelper.Copy(response, offset + 3, data, 0, count);
            return data;
        }

        public object ApplyTo(IModbusModel model)
        {
            throw new NotSupportedException();
        }

        public void FillResponse(byte[] response, int offset, object value)
        {
            response[offset + 0] = slave;
            response[offset + 1] = Code;
            response[offset + 2] = count;
            ModbusHelper.Copy((byte[])value, 0, response, offset + 3, count);
        }
    }

    //fake slave that answers any ArchiveCommand with 0xA0, 0xA1, ...
    //or with the given modbus exception code
    public class CustomSlaveStream : IModbusStream
    {
        private readonly Func<IModbusCommand, IModbusWrapper> wrap;
        private readonly byte exception;
        private readonly List<byte> buffer = new List<byte>();

        public byte[] Request { get; private set; }

        public CustomSlaveStream(Func<IModbusCommand, IModbusWrapper> wrap, byte exception = 0)
        {
            this.wrap = wrap;
            this.exception = exception;
        }

        public void Write(byte[] data)
        {
            Request = data;
            var offset = data.Length == 9 ? 0 : 6; //RTU 7+2 or TCP 6+7
            var time = (uint)(data[offset + 2] << 24 | data[offset + 3] << 16 | data[offset + 4] << 8 | data[offset + 5]);
            var count = data[offset + 6];
            var cmd = wrap(new ArchiveCommand(data[offset + 0], time, count));
            if (exception != 0)
            {
                buffer.AddRange(cmd.GetException(exception));
                return;
            }
            var value = new byte[count];
            for (var i = 0; i < count; i++) value[i] = (byte)(0xA0 + i);
            var response = new byte[cmd.ResponseLength];
            cmd.FillResponse(response, 0, value);
            buffer.AddRange(response);
        }

        public int Read(byte[] data)
        {
            var size = Math.Min(buffer.Count, data.Length);
            for (var i = 0; i < size; i++) data[i] = buffer[i];
            buffer.RemoveRange(0, size);
            return size;
        }

        public void Dispose()
        {
        }
    }
}
