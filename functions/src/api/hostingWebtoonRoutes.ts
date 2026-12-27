import * as admin from 'firebase-admin';
import type { Request } from 'firebase-functions/v2/https';
import type { Response } from 'express';
import { ApiError, db, parseJson, requireAdmin, requireMethod, writeActivityLogSafely } from './hostingCommon';
import {
    readCatalog, readEpisodeById, runWebtoonAction, saveImage,
    WebtoonActionSchema, WebtoonError, WEBTOON_PUBLIC_CACHE, type WebtoonStore,
} from './webtoonLibrary';

const store = (): WebtoonStore => ({ db, bucket: admin.storage().bucket() });

async function reply(res: Response, run: () => Promise<object>, cache?: string): Promise<void> {
    try {
        const body = await run();
        if (cache) res.set('Cache-Control', cache);
        res.status(200).json({ success: true, ...body });
    } catch (error) {
        throw error instanceof WebtoonError ? new ApiError(error.status, error.message) : error;
    }
}

const one = (value: unknown): unknown => (Array.isArray(value) ? value[0] : value);

/** 공개한 시리즈와 웹툰 목록. ?episode= 를 붙이면 그 화의 컷까지 준다. 로그인하지 않아도 읽는다. */
export async function handleWebtoon(req: Request, res: Response): Promise<void> {
    requireMethod(req, 'GET');
    const episode = one(req.query.episode);
    await reply(res, async () => (episode === undefined
        ? readCatalog(store(), false)
        : { episode: await readEpisodeById(store(), episode, false) }), WEBTOON_PUBLIC_CACHE);
}

/** 비공개까지 담은 목록과, 시리즈·웹툰의 추가·수정·삭제. 관리자만 쓴다. */
export async function handleAdminWebtoon(req: Request, res: Response): Promise<void> {
    requireMethod(req, ['GET', 'POST']);
    const auth = await requireAdmin(req);
    if (req.method === 'GET') {
        const episode = one(req.query.episode);
        await reply(res, async () => (episode === undefined
            ? readCatalog(store(), true)
            : { episode: await readEpisodeById(store(), episode, true) }));
        return;
    }
    const action = parseJson(req, WebtoonActionSchema, '입력한 내용을 다시 확인해 주세요.');
    await reply(res, async () => {
        const { result, log } = await runWebtoonAction(store(), action);
        if (log) {
            await writeActivityLogSafely({
                auth, req, action: log.action, summary: log.summary, target: { type: 'webtoon', id: log.id, label: log.label },
            });
        }
        return result;
    });
}

/** 그림 한 장을 본문 그대로 받는다. 긴 원고는 여러 컷으로 나뉘어 돌아온다. */
export async function handleAdminWebtoonImages(req: Request, res: Response): Promise<void> {
    requireMethod(req, 'POST');
    await requireAdmin(req);
    await reply(res, async () => ({
        cuts: await saveImage(store(), one(req.query.owner), one(req.query.purpose), req.rawBody ?? Buffer.alloc(0)),
    }));
}
