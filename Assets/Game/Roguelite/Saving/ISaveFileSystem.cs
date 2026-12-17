using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

/// <summary>The only way the save code touches storage. Lets the editor test runner inject crashes and failures at every operation.</summary>
public interface ISaveFileSystem
{
    bool FileExists(string path);
    byte[] ReadAllBytes(string path);
    /// <summary>Creates or truncates the file, writes everything and flushes it to the device before returning.</summary>
    void WriteAllBytesDurable(string path, byte[] bytes);
    /// <summary>Atomic rename. The destination must not exist.</summary>
    void Move(string from, string to);
    /// <summary>Atomic replace. The destination must exist. If backupOrNull is given, the previous destination becomes that file.</summary>
    void ReplaceFile(string source, string destination, string backupOrNull);
    void Copy(string from, string to, bool overwrite);
    /// <summary>Does nothing if the file does not exist.</summary>
    void Delete(string path);
    void CreateDirectory(string path);
}

public class DiskSaveFileSystem : ISaveFileSystem
{
    private const int Attempts = 4;

    private static bool IsTransient(Exception e)
    {
        if (e is FileNotFoundException || e is DirectoryNotFoundException) return false;
        return e is IOException || e is UnauthorizedAccessException;
    }

    // Antivirus or indexers can briefly lock a file. Retry a few times, then let the exception surface (the caller fails safely).
    private static void Retry(Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { action(); return; }
            catch (Exception e)
            {
                if (attempt >= Attempts || !IsTransient(e)) throw;
                Thread.Sleep(40 * attempt);
            }
        }
    }

    public bool FileExists(string path) { return File.Exists(path); }

    public byte[] ReadAllBytes(string path) { return File.ReadAllBytes(path); }

    public void WriteAllBytesDurable(string path, byte[] bytes)
    {
        Retry(delegate
        {
            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);
            }
        });
    }

    public void Move(string from, string to) { Retry(delegate { File.Move(from, to); }); }

    public void ReplaceFile(string source, string destination, string backupOrNull)
    {
        Retry(delegate { File.Replace(source, destination, backupOrNull); });
    }

    public void Copy(string from, string to, bool overwrite) { Retry(delegate { File.Copy(from, to, overwrite); }); }

    public void Delete(string path)
    {
        Retry(delegate { if (File.Exists(path)) File.Delete(path); });
    }

    public void CreateDirectory(string path) { Directory.CreateDirectory(path); }
}

/// <summary>Thrown by the in-memory file system to simulate the process dying. After it, every further operation also throws until Revive().</summary>
public class SimulatedCrashException : Exception
{
    public SimulatedCrashException(string message) : base(message) { }
}

/// <summary>
/// Test double. Every mutating operation is one numbered step. CrashAtOp = N kills the "process" at step N
/// (optionally leaving a half-written file for a write). FailAtOp = N throws one ordinary IOException at step N
/// and the "process" keeps running (disk-full, locked file...).
/// </summary>
public class InMemorySaveFileSystem : ISaveFileSystem
{
    private Dictionary<string, byte[]> files = new Dictionary<string, byte[]>();

    public int OpCount;
    public int CrashAtOp;              // 0 = disabled
    public bool PartialWriteOnCrash;
    public int FailAtOp;               // 0 = disabled
    public bool FailEveryOp;           // true = the disk rejects every write until set back to false ("storage restored")
    public bool Crashed;

    public void Revive() { Crashed = false; CrashAtOp = 0; FailAtOp = 0; }

    private void Step(string what, Action partialEffect)
    {
        if (Crashed) throw new SimulatedCrashException("process is dead: " + what);
        if (FailEveryOp) throw new IOException("simulated persistent I/O failure (" + what + ")");
        OpCount++;
        if (CrashAtOp > 0 && OpCount == CrashAtOp)
        {
            if (PartialWriteOnCrash && partialEffect != null) partialEffect();
            Crashed = true;
            throw new SimulatedCrashException("crash at step " + OpCount + " (" + what + ")");
        }
        if (FailAtOp > 0 && OpCount == FailAtOp)
        {
            FailAtOp = 0;
            throw new IOException("simulated I/O failure at step " + OpCount + " (" + what + ")");
        }
    }

    public bool FileExists(string path) { return files.ContainsKey(path); }

    public byte[] ReadAllBytes(string path)
    {
        if (!files.ContainsKey(path)) throw new FileNotFoundException(path);
        return (byte[])files[path].Clone();
    }

    public void WriteAllBytesDurable(string path, byte[] bytes)
    {
        Step("write " + path, delegate
        {
            byte[] half = new byte[bytes.Length / 2];
            Array.Copy(bytes, half, half.Length);
            files[path] = half;
        });
        files[path] = (byte[])bytes.Clone();
    }

    public void Move(string from, string to)
    {
        Step("move " + from, null);
        if (!files.ContainsKey(from)) throw new FileNotFoundException(from);
        if (files.ContainsKey(to)) throw new IOException("destination exists: " + to);
        files[to] = files[from];
        files.Remove(from);
    }

    public void ReplaceFile(string source, string destination, string backupOrNull)
    {
        Step("replace " + destination, null);
        if (!files.ContainsKey(source)) throw new FileNotFoundException(source);
        if (!files.ContainsKey(destination)) throw new FileNotFoundException(destination);
        if (backupOrNull != null) files[backupOrNull] = files[destination];
        files[destination] = files[source];
        files.Remove(source);
    }

    public void Copy(string from, string to, bool overwrite)
    {
        Step("copy " + from, null);
        if (!files.ContainsKey(from)) throw new FileNotFoundException(from);
        if (files.ContainsKey(to) && !overwrite) throw new IOException("destination exists: " + to);
        files[to] = (byte[])files[from].Clone();
    }

    public void Delete(string path)
    {
        Step("delete " + path, null);
        files.Remove(path);
    }

    public void CreateDirectory(string path) { }

    // ---- helpers for tests (these are not storage operations and are never counted or crashed)
    public Dictionary<string, byte[]> Snapshot()
    {
        Dictionary<string, byte[]> copy = new Dictionary<string, byte[]>();
        foreach (KeyValuePair<string, byte[]> kv in files) copy[kv.Key] = (byte[])kv.Value.Clone();
        return copy;
    }

    public void Restore(Dictionary<string, byte[]> snapshot)
    {
        files = new Dictionary<string, byte[]>();
        foreach (KeyValuePair<string, byte[]> kv in snapshot) files[kv.Key] = (byte[])kv.Value.Clone();
    }

    public static bool SameContent(Dictionary<string, byte[]> a, Dictionary<string, byte[]> b)
    {
        if (a.Count != b.Count) return false;
        foreach (KeyValuePair<string, byte[]> kv in a)
        {
            byte[] other;
            if (!b.TryGetValue(kv.Key, out other)) return false;
            if (other.Length != kv.Value.Length) return false;
            for (int i = 0; i < other.Length; i++) if (other[i] != kv.Value[i]) return false;
        }
        return true;
    }

    public List<string> Paths() { return new List<string>(files.Keys); }
    public void PutBytes(string path, byte[] bytes) { files[path] = (byte[])bytes.Clone(); }
    public void PutText(string path, string text) { files[path] = new System.Text.UTF8Encoding(false).GetBytes(text); }
    public string GetText(string path) { return new System.Text.UTF8Encoding(false).GetString(files[path]); }
    public void Remove(string path) { files.Remove(path); }
    public void Truncate(string path, int length) { byte[] b = files[path]; byte[] n = new byte[Math.Min(length, b.Length)]; Array.Copy(b, n, n.Length); files[path] = n; }
    public void FlipByte(string path, int index) { byte[] b = (byte[])files[path].Clone(); b[index % b.Length] ^= 0x55; files[path] = b; }
}
