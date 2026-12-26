// C entry points over Apple's FoundationModels for Wino.Core.Apple.Bindings (DeviceAiNative.cs).
//
// FoundationModels is Swift-only and starts at macOS 26 and iOS 26. The framework is linked weakly, so the app still
// starts on the older systems Wino supports, where the state answers "system update needed".
//
// Rebuild the framework with ../../build-native.sh DeviceAi after changing this file.

import Foundation
import NaturalLanguage
import os
#if canImport(FoundationModels)
import FoundationModels
#endif

public typealias WinoCallback = @convention(c) (UnsafeMutableRawPointer?, UnsafePointer<CChar>?) -> Void

/// A callback and its context, carried across concurrency domains as a bit pattern.
private struct Reply: Sendable {
    let callback: WinoCallback
    let context: UInt

    init(_ callback: WinoCallback, _ context: UnsafeMutableRawPointer?) {
        self.callback = callback
        self.context = UInt(bitPattern: context)
    }

    func send(_ result: GenerationReply) {
        let data = (try? JSONEncoder().encode(result)) ?? Data(#"{"status":"failed","text":"","error":"encoding"}"#.utf8)
        String(decoding: data, as: UTF8.self).withCString { callback(UnsafeMutableRawPointer(bitPattern: context), $0) }
    }
}

/// The status names are read by DeviceAiClient.cs.
private struct GenerationReply: Encodable, Sendable {
    var status: String
    var text = ""
    var error: String?
}

private let running = OSAllocatedUnfairLock(initialState: [UInt64: Task<Void, Never>]())

// MARK: - State

/// 0 available, 1 device not eligible, 2 Apple Intelligence turned off, 3 model not ready, 4 system too old, 5 other.
@_cdecl("wino_dai_state")
public func wino_dai_state() -> Int32 {
#if canImport(FoundationModels)
    guard #available(macOS 26.0, iOS 26.0, *) else { return 4 }
    switch SystemLanguageModel.default.availability {
    case .available: return 0
    case .unavailable(.deviceNotEligible): return 1
    case .unavailable(.appleIntelligenceNotEnabled): return 2
    case .unavailable(.modelNotReady): return 3
    case .unavailable: return 5
    }
#else
    return 1
#endif
}

/// Writes the BCP 47 code of the text's language into the buffer; false when it is not clear enough.
@_cdecl("wino_dai_language")
public func wino_dai_language(_ text: UnsafePointer<CChar>, _ buffer: UnsafeMutablePointer<CChar>, _ capacity: Int32) -> Bool {
    let recognizer = NLLanguageRecognizer()
    recognizer.processString(String(cString: text))
    guard let best = recognizer.languageHypotheses(withMaximum: 1).first, best.value >= 0.6 else { return false }
    return strlcpy(buffer, best.key.rawValue, Int(capacity)) < Int(capacity)
}

// MARK: - Generation

@_cdecl("wino_dai_generate")
public func wino_dai_generate(_ id: UInt64, _ instructions: UnsafePointer<CChar>, _ prompt: UnsafePointer<CChar>,
                              _ callback: @escaping WinoCallback, _ context: UnsafeMutableRawPointer?) {
    let reply = Reply(callback, context)
    let instructions = String(cString: instructions)
    let prompt = String(cString: prompt)
#if canImport(FoundationModels)
    guard #available(macOS 26.0, iOS 26.0, *) else {
        reply.send(GenerationReply(status: "unavailable"))
        return
    }
    running.withLock { tasks in
        tasks[id] = Task.detached(priority: .userInitiated) {
            let result = await generate(instructions, prompt)
            running.withLock { _ = $0.removeValue(forKey: id) }
            reply.send(result)
        }
    }
#else
    reply.send(GenerationReply(status: "unavailable"))
#endif
}

@_cdecl("wino_dai_cancel")
public func wino_dai_cancel(_ id: UInt64) {
    running.withLock { $0[id] }?.cancel()
}

#if canImport(FoundationModels)
@available(macOS 26.0, iOS 26.0, *)
private func generate(_ instructions: String, _ prompt: String) async -> GenerationReply {
    // Mail is often about things the default guardrails stop, such as a bill reminder or a police report. This guardrail
    // set is Apple's one for transforming text the user already has.
    let model = SystemLanguageModel(guardrails: .permissiveContentTransformations)
    guard model.isAvailable else { return GenerationReply(status: "unavailable") }
    do {
        let session = LanguageModelSession(model: model, instructions: instructions)
        let response = try await session.respond(to: prompt, options: GenerationOptions(temperature: 0.3, maximumResponseTokens: 160))
        return GenerationReply(status: "completed", text: response.content)
    } catch is CancellationError {
        return GenerationReply(status: "canceled")
    } catch let error as LanguageModelSession.GenerationError {
        let status = switch error {
        case .exceededContextWindowSize: "tooLong"
        case .assetsUnavailable: "unavailable"
        case .guardrailViolation, .refusal: "blocked"
        case .unsupportedLanguageOrLocale: "unsupportedLanguage"
        default: Task.isCancelled ? "canceled" : "failed"
        }
        return GenerationReply(status: status, error: String(describing: error))
    } catch {
        return GenerationReply(status: Task.isCancelled ? "canceled" : "failed", error: String(describing: error))
    }
}
#endif
