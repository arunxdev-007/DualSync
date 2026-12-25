import Foundation
import CoreAudio
import Darwin

private let system = AudioObjectID(kAudioObjectSystemObject)
private let prefix = "org.dualsync.route."
private struct Failure: Error, CustomStringConvertible {
    let description: String
    init(_ text: String) { description = text }
}

private func check(_ status: OSStatus, _ message: String) throws {
    if status != noErr { throw Failure("\(message) (Core Audio \(status))") }
}

private func property(_ selector: AudioObjectPropertySelector,
                      _ scope: AudioObjectPropertyScope = kAudioObjectPropertyScopeGlobal)
    -> AudioObjectPropertyAddress {
    AudioObjectPropertyAddress(mSelector: selector, mScope: scope, mElement: kAudioObjectPropertyElementMain)
}

private func current() throws -> AudioDeviceID {
    var key = property(kAudioHardwarePropertyDefaultOutputDevice)
    var result = AudioDeviceID(0)
    var size = UInt32(MemoryLayout.size(ofValue: result))
    try check(AudioObjectGetPropertyData(system, &key, 0, nil, &size, &result), "Cannot read system output")
    return result
}

private func selectOutput(_ device: AudioDeviceID) throws {
    var key = property(kAudioHardwarePropertyDefaultOutputDevice)
    var id = device
    try check(AudioObjectSetPropertyData(system, &key, 0, nil, UInt32(MemoryLayout.size(ofValue: id)), &id),
              "Cannot change system output")
}

private func stringValue(_ id: AudioDeviceID, _ selector: AudioObjectPropertySelector) throws -> String {
    var key = property(selector)
    var value: Unmanaged<CFString>?
    var size = UInt32(MemoryLayout.size(ofValue: value))
    try check(AudioObjectGetPropertyData(id, &key, 0, nil, &size, &value), "Cannot read device information")
    guard let value else { throw Failure("Missing audio device identifier") }
    return value.takeRetainedValue() as String
}

private struct Device: Encodable {
    let Id: String
    let Name: String
    let IsDefault: Bool
    let object: AudioDeviceID
    enum CodingKeys: String, CodingKey { case Id, Name, IsDefault }
}

private func outputs() throws -> [Device] {
    let selected = try current()
    var key = property(kAudioHardwarePropertyDevices)
    var bytes: UInt32 = 0
    try check(AudioObjectGetPropertyDataSize(system, &key, 0, nil, &bytes), "Cannot list audio devices")
    let stride = MemoryLayout<AudioDeviceID>.stride
    if bytes == 0 { return [] }
    var ids = [AudioDeviceID](repeating: 0, count: Int(bytes) / stride)
    try check(AudioObjectGetPropertyData(system, &key, 0, nil, &bytes, &ids), "Cannot list audio devices")
    return ids.prefix(Int(bytes) / stride).compactMap { id in
        var streams = property(kAudioDevicePropertyStreams, kAudioDevicePropertyScopeOutput)
        var size: UInt32 = 0
        guard AudioObjectGetPropertyDataSize(id, &streams, 0, nil, &size) == noErr, size > 0,
              let uid = try? stringValue(id, kAudioDevicePropertyDeviceUID), !uid.hasPrefix(prefix),
              let name = try? stringValue(id, kAudioObjectPropertyName) else { return nil }
        return Device(Id: uid, Name: name, IsDefault: id == selected, object: id)
    }
}

private func run(_ ids: [String]) throws {
    let available = try outputs()
    guard ids.count >= 2, Set(ids).count == ids.count,
          let original = available.first(where: { $0.IsDefault && $0.Id == ids[0] }),
          ids.allSatisfy({ uid in available.contains(where: { $0.Id == uid }) }) else {
        throw Failure("Devices changed. Refresh and select the outputs again.")
    }
    let members: [[String: Any]] = ids.map { uid in
        [kAudioSubDeviceUIDKey: uid, kAudioSubDeviceDriftCompensationKey: uid == original.Id ? 0 : 1]
    }
    let description: [String: Any] = [
        kAudioAggregateDeviceNameKey: "DualSync Multi-Output",
        kAudioAggregateDeviceUIDKey: prefix + UUID().uuidString,
        kAudioAggregateDeviceSubDeviceListKey: members,
        kAudioAggregateDeviceMainSubDeviceKey: original.Id,
        kAudioAggregateDeviceIsStackedKey: 1,
        kAudioAggregateDeviceIsPrivateKey: 0
    ]
    var device = AudioDeviceID(0)
    try check(AudioHardwareCreateAggregateDevice(description as CFDictionary, &device),
              "Cannot create a Multi-Output Device")
    defer {
        // Respect a manual switch made while routing. Never substitute a different UID.
        if (try? current()) == device,
           let restored = try? outputs().first(where: { $0.Id == original.Id }) {
            do { try selectOutput(restored.object) }
            catch { fputs("Check your system output. \(error)\n", stderr) }
        }
        if AudioHardwareDestroyAggregateDevice(device) != noErr {
            fputs("Check Audio MIDI Setup for a remaining DualSync device.\n", stderr)
        }
    }

    var ready = false
    for _ in 0..<40 {
        var streams = property(kAudioDevicePropertyStreams, kAudioDevicePropertyScopeOutput)
        var size: UInt32 = 0
        if AudioObjectGetPropertyDataSize(device, &streams, 0, nil, &size) == noErr && size > 0 {
            ready = true
            break
        }
        usleep(50000)
    }
    guard ready, try current() == original.object else { throw Failure("Output changed during setup.") }
    try selectOutput(device)
    for _ in 0..<40 {
        if try current() == device { break }
        usleep(50000)
    }
    guard try current() == device else { throw Failure("macOS did not switch the default output.") }
    print("READY")
    fflush(stdout)
    var pipe = pollfd(fd: STDIN_FILENO, events: Int16(POLLIN), revents: 0)
    while poll(&pipe, 1, 1000) == 0 {
        let connected = Set(try outputs().map(\.Id))
        guard try current() == device, Set(ids).isSubset(of: connected) else {
            throw Failure("Your output changed. Refresh devices to start again.")
        }
    }
}

do {
    switch CommandLine.arguments.dropFirst().first {
    case "list":
        FileHandle.standardOutput.write(try JSONEncoder().encode(outputs()))
    case "route":
        try run(Array(CommandLine.arguments.dropFirst(2)))
    default: throw Failure("Expected list or route.")
    }
} catch {
    fputs("\(error)\n", stderr)
    exit(1)
}
