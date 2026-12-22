import { notFound } from "next/navigation";
import { getServerProductBySlug } from "@/lib/server-api";
import { ProductDetailClient } from "@/components/ProductDetailClient";

export default async function ProductDetailPage({
  params
}: {
  params: Promise<{ slug: string }>;
}) {
  const { slug } = await params;
  const product = await getServerProductBySlug(slug);
  if (!product) notFound();
  return <ProductDetailClient product={product} />;
}
