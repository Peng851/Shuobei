"""Test the shipping WebSocket and HTTP clients against a local protocol fixture."""
import asyncio
import json
import sys
import base64
import io
import wave
from aiohttp import WSMsgType, web


async def serve(request):
    path = request.path[1:]
    if path.startswith(("speech-","long-")):
        vendor=path.split("-",1)[1]
        assert request.headers["Authorization"] == "Bearer demo-" + vendor
        data=await request.post()
        if vendor=="DeepSeek":
            assert set(data)=={"file"}
        else:
            assert data["model"]=={"Zhipu":"glm-asr-2512","Groq":"whisper-large-v3-turbo","SiliconFlow":"FunAudioLLM/SenseVoiceSmall",
                                   "OpenRouter":"openai/whisper-1","Custom":"team/asr"}[vendor]
        with wave.open(data["file"].file, "rb") as w:
            if path.startswith("long-"):
                assert w.getframerate()==8000 and w.getnframes()<=8000*(30 if vendor=="Zhipu" else 120)
                pcm=w.readframes(w.getnframes())
                if pcm[0]==11:
                    request.app["samples"][vendor]=len(pcm)
                    return web.json_response({"text":"起点"})
                assert pcm[-1]==12 and len(pcm)+request.app["samples"][vendor]==16000*(31 if vendor=="Zhipu" else 121)
                return web.json_response({"text":"末尾"})
            assert w.getframerate()==16000 and w.readframes(50)==bytes(range(100))
        return web.json_response({"text":"下午见"})
    if path == "redirect-test":
        return web.Response(status=307,headers={"Location":"/forbidden"})
    if path == "route-bailian":
        assert request.headers["Authorization"]=="Bearer speech-test"
        body=await request.json()
        assert body["model"]=="glm-5.2-fast-preview" and body["enable_thinking"] is False
        reply=json.dumps({"paragraphs":["下午见。"]}, ensure_ascii=False)
        return web.json_response({"choices":[{"finish_reason":"stop","message":{"content":reply}}]})
    if path in ("edit-OpenAI","edit-OpenRouter","edit-DeepSeek","edit-Zhipu","edit-Custom","edit-Groq","edit-SiliconFlow"):
        assert request.headers["Authorization"] == "Bearer demo-" + path[5:]
        body=await request.json()
        vendor=path[5:]
        assert body["model"] == {"DeepSeek":"deepseek-flash","Zhipu":"glm-4.7-flash","SiliconFlow":"deepseek-ai/DeepSeek-V4-Flash",
                                  "Groq":"openai/gpt-oss-20b","OpenRouter":"openai/gpt-5.4-mini","OpenAI":"gpt-5.4-mini","Custom":"team/fast"}[vendor]
        assert "speech-test" not in json.dumps(body) and "demo-" not in json.dumps(body)
        assert json.loads(body["messages"][1]["content"])["transcript"]=="下午见"
        if vendor=="Custom":
            assert set(body)=={"messages","model"}
        if vendor in ("DeepSeek","Zhipu"):
            assert body["thinking"]=={"type":"disabled"} and "enable_thinking" not in body
        if vendor=="Groq":
            assert body["reasoning_effort"]=="low"
        if vendor=="OpenAI":
            assert body["store"] is False
        if vendor=="SiliconFlow":
            assert body["enable_thinking"] is False
        return web.json_response({"choices":[{"finish_reason":"stop","message":{"content":"下午见。"}}]})
    if path.startswith("openai-"):
        assert request.headers.get("Authorization") == "Bearer openai-fixture"
        if path.startswith("openai-buffer"):
            ws=web.WebSocketResponse()
            await ws.prepare(request)
            await ws.send_json({"type":"session.created"})
            update=await ws.receive_json()
            inp=update["session"]["audio"]["input"]
            assert inp["transcription"]=={"model":"gpt-transcribe"} and inp["turn_detection"] is None
            assert inp["format"]=={"type":"audio/pcm","rate":24000}
            await ws.send_json({"type":"session.updated"})
            audio=bytearray()
            while True:
                evt=await ws.receive_json()
                if evt["type"]=="input_audio_buffer.commit":break
                assert evt["type"]=="input_audio_buffer.append"
                audio.extend(base64.b64decode(evt["audio"]))
            assert len(audio)==6000 and audio[0]==1 and audio[-1]==2
            await ws.send_json({"type":"conversation.item.input_audio_transcription.completed","item_id":"other","transcript":"不可提交"})
            if path.endswith("failed"):
                await ws.send_json({"type":"conversation.item.input_audio_transcription.failed","item_id":"ours"})
            else:
                await ws.send_json({"type":"conversation.item.input_audio_transcription.completed","item_id":"ours","transcript":"完整句尾"})
            await ws.send_json({"type":"input_audio_buffer.committed","item_id":"ours"})
            await ws.close()
            return ws
        if path == "openai-transcribe":
            form = await request.post()
            assert form["model"] == "gpt-transcribe" and form["file"].content_type == "audio/wav"
            with wave.open(form["file"].file, "rb") as recording:
                assert recording.getframerate() == 16000 and recording.getsampwidth() == 2
                assert recording.getnchannels() == 1 and recording.readframes(50) == bytes(range(100))
            return web.json_response({"text": "明天下午在图书馆见。"})
        if path == "openai-quota":
            return web.json_response({"error":{"code":"credit_balance_exhausted"}},status=429)
        assert path == "openai-polish"
        body = await request.json()
        assert body["model"] == "gpt-5.4-mini" and body["store"] is False and "enable_thinking" not in body
        assert json.loads(body["messages"][1]["content"])["transcript"] == "明天下午在图书馆见。"
        return web.json_response({"choices":[{"finish_reason":"stop","message":{"content":"明天下午在图书馆见。"}}]})
    assert request.headers.get("Authorization") == "Bearer fixture-only"
    if request.method == "POST":
        body = await request.json()
        if body["model"] == "qwen3-asr-flash":
            uri = body["messages"][0]["content"][0]["input_audio"]["data"]
            assert uri.startswith("data:audio/wav;base64,")
            with wave.open(io.BytesIO(base64.b64decode(uri.split(",", 1)[1]))) as recording:
                assert recording.getframerate() == 16000 and recording.getsampwidth() == 2
                assert recording.getnchannels() == 1 and recording.getnframes() > 0
            return web.json_response({"choices":[{"finish_reason":"stop","message":{"content":"收到"}}]})
        content = json.loads(body["messages"][1]["content"])
        if path == "position":
            assert content["transcript"] == "主入口应该放在订单或发票的项目下面。"
            assert "先还原句意" in body["messages"][0]["content"]
            paragraphs = ["主入口应该放在下面。","订单或发票的项目。","另外，明天要发布新版本。"]
            if body["model"] != "glm-5.2-fast-preview":
                paragraphs = [{"text": p} for p in paragraphs]
            reply = json.dumps({"paragraphs": paragraphs}, ensure_ascii=False)
            return web.json_response({"choices":[{"finish_reason":"stop","message":{"content":reply}}]})
        if path == "word-context":
            assert content["glossary"] == "权力" and content["candidates"] == ["权利 / 权力"]
            raw = content["units"][0]["speech"] if "units" in content else content["transcript"]
            assert raw == "公民享有权利，部门依法行使权利"
            out = "公民享有权利，部门依法行使权力"
            payload = {"paragraphs":[out]} if body["model"] == "glm-5.2-fast-preview" else {"topic":"设计","corrections":[],"text":out}
            return web.json_response({"choices":[{"finish_reason":"stop","message":{"content":json.dumps(payload,ensure_ascii=False)}}]})
        if path == "forbidden":
            return web.Response(status=403)
        if path == "cancel-edit":
            await asyncio.sleep(1.3)
        if path == "library-edit":
            request.app["library_calls"].append(None)
            if len(request.app["library_calls"]) == 2:
                return web.Response(status=403)
        if body["model"] == "glm-5.2-fast-preview":
            assert body["enable_thinking"] is False and body["reasoning_effort"] == "none"
            assert body["temperature"] == 0.2
            if "instruction" in content:
                assert "response_format" not in body and content["selection"] == "发过来"
                reply = "请发给我。"
            else:
                assert body["response_format"] == {"type": "json_object"}
                assert "units" not in content and "selection" not in content
                speech = content["transcript"]
                if path in ("glm-layers", "glm-story", "glm-contrast"):
                    rules = body["messages"][0]["content"]
                    assert '"paragraphs"' in rules and "不得列清单或自行分段" not in rules
                    assert "每个元素只写一段正文" in rules and "独立的要求" in rules
                    if path == "glm-layers":
                        assert speech == "预览时右边的字被遮住了，小屏幕上尤其明显。\n\n我希望面板可以拖动宽度，关掉以后还能记住。"
                        sections = ["预览时右边的字被遮住了，小屏幕上尤其明显。", "我希望面板可以拖动宽度，关掉以后还能记住。"]
                    elif path == "glm-story":
                        sections = ["我到库房拿了\n样品，带回办公室核对了颜色。\n看完就交给了采购。"]
                    else:
                        assert "另外" in speech
                        sections = ["本周的页面已经改完了。", "另一个项目还缺两张图，得等摄影师发来。", "下周的拍摄谁来跟进？"]
                    reply = json.dumps({"paragraphs":sections},ensure_ascii=False)
                    return web.json_response({"choices":[{"finish_reason":"stop","message":{"content":reply}}]})
                if path.startswith("glm-"):
                    assert "JML" not in speech and "GLM" in speech
                    assert "adjacent_text" not in content and "vocabulary" in content
                    text = "智谱的 GLM 模型能不能用。"
                else:
                    text = "收到。" if speech == "收到" else "明天下午三点开会。"
                sections = [] if path == "glm-missing" else [text]
                if path == "library-edit":
                    sections = ["会议室已经订好了。", text]
                reply = json.dumps({"paragraphs": sections}, ensure_ascii=False)
            return web.json_response({"choices":[{"finish_reason":"stop","message":{"content":reply}}]})
        if path == "polish":
            assert content["application"] == "notepad" and "selection" not in content
            assert content["style"] == "自然聊天" and content["glossary"] == "说呗"
        elif path == "edit":
            assert content["selection"] == "发过来"
        elif path.startswith("context-"):
            assert body["response_format"] == {"type":"json_object"}
            assert content["candidates"] == ["野梅 / 页眉：排版用页眉，植物用野梅"]
            assert content["transcript"] == "看看野梅样式" and content["glossary"] == "EchoNote\n页眉\n书笺"
            answer = {"topic":"界面","corrections":["页眉"],"text":"看看页眉样式。"}
            if path == "context-missing":
                del answer["text"]
            data = "invalid" if path == "context-broken" else json.dumps(answer, ensure_ascii=False)
            return web.json_response({"choices":[{"finish_reason":"stop","message":{"content":data}}]})
        text = {"edit": "请发给我。", "empty": "", "soft-wrap": "货已经签收，  \n仓库还没收到。  \n请查一下。",
                "edit-lines": "标题\n副标题。", "lost-tail":"工单编号是732。蓝色。Zebra。",
                "invented-clause":"工单编号是732。蓝色。Zebra。能不能先等等？请先联系售后申请退款并重新提交完整的处理工单。",
                "broken-wrap":"工单编号是732。蓝色。Zebra。\n\n能不能先等等？"}.get(path, "明天下午三点开会。")
        if path == "spoken-points":
            assert "point" in body["messages"][0]["content"] and body["response_format"] == {"type":"json_object"}
            blocks=[(0,"我说下使用感受。"), (1,"字号偏小，\n手机上看不清。"), (2,"2. 按钮的位置。"), (3,"保留配色。"), (0,"以上就是我的反馈。")]
            text=json.dumps({"paragraphs":[{"point":n,"text":t} for n,t in blocks]},ensure_ascii=False)
        if path == "inline-points":
            text=json.dumps({"paragraphs":[{"point":0,"text":content["transcript"]}]},ensure_ascii=False)
        if path == "dropped-point":
            assert "\r\n1. 字号太小。" in content["transcript"] and "\r\n3. 我想保留配色。" in content["transcript"]
            text=json.dumps({"paragraphs":[{"point":1,"text":"字号太小。"},{"point":3,"text":"我想保留配色。"}]},ensure_ascii=False)
        if path in ("topics","broken-layout","one-subject","same-project"):
            assert "paragraphs" in body["messages"][0]["content"]
            paragraphs = [{"subject":"会议","text":"三点在二楼开会。"},{"subject":"花园","text":"阳台的番茄开花了。"}]
            if path == "broken-layout":
                del paragraphs[1]["text"]
            if path == "one-subject":
                paragraphs = [{"subject":"查件","text":"货已经签收，  \n\n仓库还没收到。\n请查一下。"}]
            if path == "same-project":
                assert body["model"] == "qwen-flash" and body["enable_thinking"] is False
                assert body["response_format"] == {"type":"json_object"}
                paragraphs = [{"subject":"现场","text":"仓库上午清点了三遍。"}, {"subject":"安排","text":"下午把结果发给采购。"}]
            text = json.dumps({"paragraphs":paragraphs},ensure_ascii=False)
        if path == "desktop-edit" and content.get("transcript") == "收到":
            text = "收到。"
        return web.json_response({"choices": [{"finish_reason": "length" if path == "truncated" else "stop",
                                               "message": {"content": text}}]})
    ws = web.WebSocketResponse()
    await ws.prepare(request)
    start = await ws.receive_json()
    task = start["header"]["task_id"]
    assert start["header"]["action"] == "run-task"
    assert start["payload"]["model"] == "qwen-audio-3.1-asr-flash-streaming"
    assert start["payload"]["parameters"]["sample_rate"] == 16000
    assert start["payload"]["parameters"]["max_sentence_silence"] == 1300

    async def event(name, payload=None):
        await ws.send_json({"header": {"task_id": "wrong" if path == "wrong-id" else task,
                                       "event": name}, "payload": payload or {}})

    async def sentence(offset, text, final):
        await event("result-generated", {"output": {"sentence": {"begin_time": offset,
                    "text": text, "sentence_end": final, "heartbeat": False}}})

    if path == "failed":
        await event("task-failed")
    elif path == "wrong-id":
        await event("task-started")
    elif path in ("asr", "quick", "desktop", "empty-recording", "short-recording", "short-fallback"):
        if path == "quick":
            await asyncio.sleep(.6)
        await event("task-started")
        audio = b""
        async for message in ws:
            if message.type == WSMsgType.BINARY:
                audio += message.data
                if len(audio) == 4:
                    await sentence(0, "明天上午", False)
                    await sentence(0, "明天上午九点开会。", True)
            elif message.type == WSMsgType.TEXT:
                assert json.loads(message.data)["header"] == {"action": "finish-task", "task_id": task, "streaming": "duplex"}
                tail = bytes(6 * 3200)
                assert audio.endswith(tail)
                audio = audio[:-len(tail)]
                if path in ("empty-recording","short-fallback"):
                    if path == "short-fallback":
                        await sentence(0, "收", False)
                    await event("task-finished")
                    break
                if path == "quick":
                    assert audio == bytes(range(1, 129)) * 50
                    await asyncio.sleep(.2)
                    await sentence(0,"收到",True)
                    await event("task-finished")
                    break
                if path == "asr":
                    assert audio == bytes(range(1, 9))
                elif path == "desktop":
                    assert len(audio) > 100000
                await sentence(1000, "不对，改到下午三点。", True)
                await sentence(0, "明天上午十点开会。", True)
                await event("task-finished")
                break
    await ws.close()
    return ws


async def run(client, *flags):
    app = web.Application(client_max_size=8*1024*1024)
    app["samples"]={}
    app["library_calls"] = []
    app.router.add_route("*", "/{path}", serve)
    runner = web.AppRunner(app)
    await runner.setup()
    try:
        site = web.TCPSite(runner, "127.0.0.1", 0)
        await site.start()
        port = runner.addresses[0][1]
        child = await asyncio.create_subprocess_exec(client, str(port), *flags)
        try:
            return await asyncio.wait_for(child.wait(), timeout=100)
        finally:
            if child.returncode is None:
                child.terminate()
                await child.wait()
    finally:
        await runner.cleanup()


if __name__ == "__main__":
    sys.exit(asyncio.run(run(*sys.argv[1:])))
