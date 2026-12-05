//Copyright (c) 2025 Denys Dragunov, dragunovdenis@gmail.com
//Permission is hereby granted, free of charge, to any person obtaining a copy
//of this software and associated documentation files(the "Software"), to deal
//in the Software without restriction, including without limitation the rights
//to use, copy, modify, merge, publish, distribute, sublicense, and /or sell
//copies of the Software, and to permit persons to whom the Software is furnished
//to do so, subject to the following conditions :

//The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

//THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
//INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A
//PARTICULAR PURPOSE AND NONINFRINGEMENT.IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT
//HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION
//OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
//SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

#include "RNN.h"
#include <memory>
#include "Math/LinAlg4d.h"
#include "NeuralNet/InOutMData.h"
#include "NeuralNet/LazyVector.h"
#include "NeuralNet/MNet.h"
#include "DataConversionUtils.h"

using namespace DeepLearning;

namespace BAnalyzerNative
{
	namespace
	{
		/// <summary>
		/// Returns "true" if the given identifier corresponds to an activation function supported by recurrent layers.
		/// </summary>
		bool is_supported_activation(const int id)
		{
			return id == static_cast<int>(ActivationFunctionId::SIGMOID) ||
				id == static_cast<int>(ActivationFunctionId::TANH) ||
				id == static_cast<int>(ActivationFunctionId::RELU) ||
				id == static_cast<int>(ActivationFunctionId::LINEAR);
		}

		/// <summary>
		/// Returns "true" if the given identifier corresponds to a supported cost function.
		/// </summary>
		bool is_supported_cost(const int id)
		{
			return id == static_cast<int>(CostFunctionId::SQUARED_ERROR) ||
				id == static_cast<int>(CostFunctionId::CROSS_ENTROPY);
		}
	}

	RNN::RNN(const int time_depth, const int layer_item_sizes_count, const int* layer_item_sizes) :
		RNN(time_depth, layer_item_sizes_count, layer_item_sizes, nullptr, 5.0, 1.0, 0, false)
	{}

	RNN::RNN(const int time_depth, const int layer_item_sizes_count, const int* layer_item_sizes,
		const int* activation_ids, const double gradient_clip, const double rec_weight_scale,
		const unsigned int seed, const bool use_seed)
	{
		if (layer_item_sizes_count < 2 || layer_item_sizes == nullptr)
			throw std::exception("Can't construct the net: at least two item sizes are expected.");

		if (time_depth < 1)
			throw std::exception("Can't construct the net: time depth must be positive.");

		for (auto size_id = 0; size_id < layer_item_sizes_count; ++size_id)
			if (layer_item_sizes[size_id] < 1)
				throw std::exception("Can't construct the net: item sizes must be positive.");

		if (activation_ids)
			for (auto layer_id = 0; layer_id < layer_item_sizes_count - 1; ++layer_id)
				if (!is_supported_activation(activation_ids[layer_id]))
					throw std::exception("Can't construct the net: unsupported activation function.");

		// The random generators are thread-local, so seeding must happen
		// on the same thread (and within the same call) as the weights initialization.
		if (use_seed)
			MNet<CpuDC>::reset_random_generator(seed);

		Index4d in_size{ {1, 1, layer_item_sizes[0]}, time_depth };

		for (auto layer_id = 1; layer_id < layer_item_sizes_count; ++layer_id)
		{
			const auto func_id = activation_ids ?
				static_cast<ActivationFunctionId>(activation_ids[layer_id - 1]) : ActivationFunctionId::SIGMOID;

			in_size = _net.append_layer<RMLayer>(in_size, Index4d{ {1, 1, layer_item_sizes[layer_id]}, time_depth },
				FillRandomNormal, func_id, static_cast<Real>(gradient_clip), static_cast<Real>(rec_weight_scale));
		}

		// Do not let the seeded generator affect subsequent (non-seeded) constructions on this thread.
		if (use_seed)
			MNet<CpuDC>::reset_random_generator();

		init_auxiliary_data();
	}

	void RNN::init_auxiliary_data()
	{
		_context = _net.allocate_context();
		_plain_input_size = static_cast<int>(_net.in_size().xyz.coord_prod() * _net.in_size().w);
		_plain_output_size = static_cast<int>(_net.out_size().xyz.coord_prod() * _net.out_size().w);
	}

	void RNN::evaluate_raw(const double* input, double* output) const
	{
		thread_local LazyVector<CpuDC::tensor_t> input_lazy{};
		const auto in_size = _net.in_size();
		input_lazy.resize(in_size.w);
		DataConversionUtils::fill_lazy_vector(in_size.xyz.coord_prod(), input, input_lazy);

		thread_local InOutMData<CpuDC> cache{};
		_net.act(input_lazy, cache);

		DataConversionUtils::pack_lazy_vector(cache.out(), output);
	}

	void RNN::evaluate(const int size, const double* input, LazyVector<double>& output) const
	{
		if (size != _plain_input_size)
			throw std::exception("Invalid input data.");

		output.resize(_plain_output_size);
		evaluate_raw(input, output.begin());
	}

	void RNN::evaluate_batch(const int sample_count, const int in_size, const double* input,
		const int out_size, double* output) const
	{
		if (sample_count < 0 ||
			static_cast<long long>(sample_count) * _plain_input_size != in_size ||
			static_cast<long long>(sample_count) * _plain_output_size > out_size)
			throw std::exception("Invalid input or output size.");

		if (sample_count > 0 && (input == nullptr || output == nullptr))
			throw std::exception("Invalid input or output buffer.");

		for (auto sample_id = 0; sample_id < sample_count; ++sample_id)
			evaluate_raw(input + static_cast<long long>(sample_id) * _plain_input_size,
				output + static_cast<long long>(sample_id) * _plain_output_size);
	}

	void RNN::train(const int in_aggregate_size, const double* input_aggregate, const int ref_aggregate_size,
		const double* reference_aggregate, const double learning_rate)
	{
		train(in_aggregate_size, input_aggregate, ref_aggregate_size, reference_aggregate, learning_rate,
			0.0, static_cast<int>(CostFunctionId::CROSS_ENTROPY));
	}

	void RNN::train(const int in_aggregate_size, const double* input_aggregate, const int ref_aggregate_size,
		const double* reference_aggregate, const double learning_rate, const double reg_factor,
		const int cost_function_id)
	{
		if (!is_supported_cost(cost_function_id))
			throw std::exception("Unsupported cost function.");

		if (in_aggregate_size <= 0 || in_aggregate_size % _plain_input_size != 0 ||
			ref_aggregate_size <= 0 || ref_aggregate_size % _plain_output_size != 0)
			throw std::exception("Invalid input.");

		const auto training_pair_count = in_aggregate_size / _plain_input_size;

		if (training_pair_count != ref_aggregate_size / _plain_output_size)
			throw std::exception("Invalid input: inconsistent number of input and reference items.");

		thread_local LazyVector<LazyVector<CpuDC::tensor_t>> input_lazy{};
		input_lazy.resize(training_pair_count);

		thread_local LazyVector<LazyVector<CpuDC::tensor_t>> reference_lazy{};
		reference_lazy.resize(training_pair_count);

		auto raw_input_begin = input_aggregate;
		auto raw_reference_begin = reference_aggregate;

		const auto in_size = _net.in_size();
		const auto in_item_size = in_size.xyz.coord_prod();
		const auto out_size = _net.out_size();
		const auto ref_item_size = out_size.xyz.coord_prod();

		for (auto pair_id = 0; pair_id < training_pair_count; ++pair_id)
		{
			auto& in = input_lazy[pair_id];
			in.resize(in_size.w);
			DataConversionUtils::fill_lazy_vector(in_item_size, raw_input_begin, in);
			raw_input_begin += _plain_input_size;

			auto& ref = reference_lazy[pair_id];
			ref.resize(out_size.w);
			DataConversionUtils::fill_lazy_vector(ref_item_size, raw_reference_begin, ref);
			raw_reference_begin += _plain_output_size;
		}

		thread_local LazyVector<std::span<const CpuDC::tensor_t>> input_spans{};
		input_spans.resize(training_pair_count);
		thread_local LazyVector<std::span<const CpuDC::tensor_t>> reference_spans{};
		reference_spans.resize(training_pair_count);

		for (auto pair_id = 0; pair_id < training_pair_count; ++pair_id)
		{
			input_spans[pair_id] = input_lazy[pair_id].to_span_read_only();
			reference_spans[pair_id] = reference_lazy[pair_id].to_span_read_only();
		}

		_net.learn(input_spans, reference_spans,
			CostFunction<CpuDC::tensor_t>(static_cast<CostFunctionId>(cost_function_id)),
			static_cast<Real>(learning_rate), static_cast<Real>(reg_factor), _context);
	}

	std::string RNN::serialize() const
	{
		return MsgPack::pack(_net).str();
	}

	RNN* RNN::deserialize(const int size, const char* data)
	{
		if (size <= 0 || data == nullptr)
			throw std::exception("Invalid serialized data.");

		const auto handle = msgpack::unpack(data, static_cast<std::size_t>(size));
		auto result = std::unique_ptr<RNN>(new RNN());
		result->_net = handle.get().as<MNet<CpuDC>>();

		if (result->_net.layer_count() == 0)
			throw std::exception("Invalid serialized data: the net has no layers.");

		result->init_auxiliary_data();
		return result.release();
	}

	Index4d RNN::in_size() const
	{
		return _net.in_size();
	}

	Index4d RNN::out_size() const
	{
		return _net.out_size();
	}

	int RNN::layer_count() const
	{
		return static_cast<int>(_net.layer_count());
	}
}
