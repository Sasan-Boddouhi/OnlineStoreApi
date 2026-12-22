import { notFound } from "next/navigation";
import { getServerStaticPage } from "@/lib/server-api";
import { formatPersianDate } from "@/lib/money";

export default async function StaticCmsPage({
  params
}: {
  params: Promise<{ slug: string }>;
}) {
  const { slug } = await params;
  const page = await getServerStaticPage(slug);
  if (!page || !page.isPublished) notFound();

  return (
    <article className="mx-auto max-w-3xl px-4 py-12">
      <div className="card p-8">
        <h1 className="mb-2 text-2xl font-extrabold text-ink">{page.title}</h1>
        <div className="mb-6 border-b border-line pb-4 text-xs text-ink-faint">
          آخرین به‌روزرسانی: {formatPersianDate(page.updatedAtUtc, false)}
        </div>
        <div
          className="prose prose-stone max-w-none text-sm leading-8 text-ink"
          dangerouslySetInnerHTML={{ __html: page.contentHtml }}
        />
      </div>
    </article>
  );
}
